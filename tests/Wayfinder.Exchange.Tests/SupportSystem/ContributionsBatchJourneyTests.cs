using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Engine.Services;
using Wayfinder.Engine.Stores;
using Wayfinder.Exchange.SupportSystem;
using Wayfinder.Exchange.Targets;
using Wayfinder.Models.ServiceDesign;
using Wayfinder.Services.Sanitization;

namespace Wayfinder.Exchange.Tests.SupportSystem;

/// <summary>
/// The whole phase 2 loop through the real Wayfinder engine, in process: a person uploads a file,
/// Exchange checks it, they review only the failing rows and correct them in Wayfinder's bulk data
/// review, Exchange checks the file again with their corrections, and the clean records commit to
/// the target with who corrected what.
/// </summary>
public class ContributionsBatchJourneyTests
{
    private const string Tenant = "tenant";
    private const string User = "data.officer";
    private static readonly string Example = Path.Combine("examples", "contributions");

    private static readonly ActorProfile DataTeam = new()
    {
        VisibleQueues = ["data-team"],
        StartableQueues = ["data-team"],
        ActionableQueues = ["data-team"],
        RestrictToInstanceOwner = false,
    };

    private sealed record Host(ProcessManagerEngine Engine, InMemoryServiceRequestFileStorage Files, InMemoryBulkDatasetStore Datasets, InMemoryExchangeTarget Target);

    private static Host Build()
    {
        ExchangeRegistration.EnsureRegistered();
        var files = new InMemoryServiceRequestFileStorage();
        var datasets = new InMemoryBulkDatasetStore(files);
        var target = new InMemoryExchangeTarget();
        var client = new ExchangeSupportSystemClient(ExchangeRegistration.Catalog, new ExchangeHost(files, target, datasets, TimeProvider.System));
        var engine = new ProcessManagerEngine(
            NullLogger.Instance,
            new SingleDefinitionServiceBlueprintStore(ServiceBlueprintYaml.Deserialize(File.ReadAllText(Path.Combine(Example, "contributions-batch.yaml")))),
            new PassthroughContentSanitizer(),
            supportSystemClients: [client],
            bulkDatasetStore: datasets);
        return new Host(engine, files, datasets, target);
    }

    private static async Task<ServiceRequestResponseEnvelope> UploadAsync(Host host, string csv, string fileName = "contributions.csv")
    {
        var started = host.Engine.GetCurrent("contributions-batch", Tenant, User, DataTeam);
        await using var content = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var key = await host.Files.SaveAsync(started.InstanceId, "contributionsFile", content, fileName);
        var file = new ServiceRequestFileReference { StorageKey = key, OriginalFileName = fileName, ContentType = "text/csv", SizeBytes = csv.Length };
        var submitted = host.Engine.Advance(started.InstanceId, Tenant, User, DataTeam, "submit", started.StateVersion, new Dictionary<string, object?> { ["contributionsFile"] = file });
        submitted.ResponseState.Should().Be("defer", string.Join("; ", submitted.Problems.Select(p => $"{p.Code}: {p.Message}")));
        return host.Engine.GetCurrent("contributions-batch", Tenant, User, DataTeam, submitted.InstanceId);
    }

    private static string[] Actions(ServiceRequestResponseEnvelope envelope) => [.. envelope.Render!.AvailableActions.Select(action => action.ActionKey)];

    private static string DatasetId(ServiceRequestResponseEnvelope envelope) =>
        envelope.Render!.Components.Single(component => component.DatasetId is not null).DatasetId!;

    [Fact]
    public async Task A_person_reviews_only_the_failing_rows_corrects_them_and_commits_the_clean_file()
    {
        var host = Build();
        var review = await UploadAsync(host, File.ReadAllText(Path.Combine(Example, "contributions.csv")));

        review.Render!.StateDisplayName.Should().Be("Review the contributions file");
        Actions(review).Should().Contain("recheck").And.NotContain("commit");
        var datasetId = DatasetId(review);
        var attention = await host.Datasets.GetRowsAsync(review.InstanceId, datasetId, BulkDatasetRowFilter.HasError, 0, 50);
        attention!.Rows.Select(row => row.RowKey).Should().Equal("R6", "R7", "R8", "R9");

        await host.Datasets.ApplyCorrectionAsync(review.InstanceId, datasetId, "R6", new Dictionary<string, string?> { ["nino"] = "QQ123458C" }, User);
        await host.Datasets.ApplyCorrectionAsync(review.InstanceId, datasetId, "R7", new Dictionary<string, string?> { ["payDate"] = "28/02/2026" }, User);
        await host.Datasets.ApplyCorrectionAsync(review.InstanceId, datasetId, "R8", new Dictionary<string, string?> { ["pensionablePay"] = "2750.00" }, User);
        await host.Datasets.ApplyCorrectionAsync(review.InstanceId, datasetId, "R9", new Dictionary<string, string?> { ["basis"] = "F" }, User);
        var rechecked = host.Engine.Advance(review.InstanceId, Tenant, User, DataTeam, "recheck", review.StateVersion, null);
        rechecked.ResponseState.Should().Be("defer");
        var round2 = host.Engine.GetCurrent("contributions-batch", Tenant, User, DataTeam, review.InstanceId);

        Actions(round2).Should().Contain("commit", "nothing has an error now; rows with a warning commit as they are");
        var committing = host.Engine.Advance(round2.InstanceId, Tenant, User, DataTeam, "commit", round2.StateVersion, null);
        committing.ResponseState.Should().Be("defer");
        var done = host.Engine.GetCurrent("contributions-batch", Tenant, User, DataTeam, round2.InstanceId);

        done.Render!.StateDisplayName.Should().Be("Contributions file committed");
        host.Target.Records.Should().HaveCount(7);
        host.Target.Records.Single(record => record.Key == "M000003").Corrections
            .Should().ContainSingle(correction => correction.Column == "nino" && correction.Value == "QQ123458C" && correction.CorrectedBy == User);
    }

    [Fact]
    public async Task A_later_round_keeps_an_earlier_rounds_corrections_and_who_made_them()
    {
        var host = Build();
        var review = await UploadAsync(host, File.ReadAllText(Path.Combine(Example, "contributions.csv")));
        await host.Datasets.ApplyCorrectionAsync(review.InstanceId, DatasetId(review), "R6", new Dictionary<string, string?> { ["nino"] = "QQ123458C" }, "first.person");
        var round2 = Recheck(host, review);

        await host.Datasets.ApplyCorrectionAsync(round2.InstanceId, DatasetId(round2), "R7", new Dictionary<string, string?> { ["payDate"] = "28/02/2026" }, "second.person");
        var round3 = Recheck(host, round2);
        var errors = await host.Datasets.GetRowsAsync(round3.InstanceId, DatasetId(round3), BulkDatasetRowFilter.HasError, 0, 50);

        errors!.Rows.Select(row => row.RowKey).Should().Equal("R8", "R9");
    }

    private static ServiceRequestResponseEnvelope Recheck(Host host, ServiceRequestResponseEnvelope at)
    {
        var advanced = host.Engine.Advance(at.InstanceId, Tenant, User, DataTeam, "recheck", at.StateVersion, null);
        return host.Engine.GetCurrent("contributions-batch", Tenant, User, DataTeam, advanced.InstanceId);
    }

    [Fact]
    public async Task A_file_that_does_not_match_the_blueprint_is_rejected_with_the_reason()
    {
        var host = Build();

        var rejected = await UploadAsync(host, "Name,Amount\nAda,1\n");

        rejected.Render!.StateDisplayName.Should().Be("The file could not be checked");
        Actions(rejected).Should().Contain("upload-again");
    }
}
