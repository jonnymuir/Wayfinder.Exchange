using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Engine.Services;
using Wayfinder.Engine.Stores;
using Wayfinder.Exchange.SqlServer;
using Wayfinder.Exchange.SupportSystem;
using Wayfinder.Exchange.Tests.SupportSystem;
using Wayfinder.Models.ServiceDesign;
using Wayfinder.Services.Sanitization;

namespace Wayfinder.Exchange.Tests.SqlServer;

/// <summary>A problem the target finds reaches the person: shown on the review page, and a commit it refuses is rejected with the reason.</summary>
[Collection(SqlServerGroup.Name)]
public class RefusedCommitJourneyTests(SqlServerContainer sql)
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

    [Fact]
    public async Task A_target_with_no_table_for_the_record_set_shows_the_problem_and_rejects_the_commit()
    {
        ExchangeRegistration.EnsureRegistered();
        var files = new InMemoryServiceRequestFileStorage();
        var datasets = new InMemoryBulkDatasetStore(files);
        var target = new SqlServerExchangeTarget(new SqlServerTargetOptions { ConnectionString = sql.NewDatabase("SELECT 1"), Bindings = [] });
        var engine = new ProcessManagerEngine(
            NullLogger.Instance,
            new SingleDefinitionServiceBlueprintStore(ServiceBlueprintYaml.Deserialize(File.ReadAllText(Path.Combine(Example, "contributions-batch.yaml")))),
            new PassthroughContentSanitizer(),
            supportSystemClients: [new ExchangeSupportSystemClient(ExchangeRegistration.Catalog, new ExchangeHost(files, target, datasets, TimeProvider.System))],
            bulkDatasetStore: datasets);
        var started = engine.GetCurrent("contributions-batch", Tenant, User, DataTeam);
        var csv = File.ReadAllText(Path.Combine(Example, "contributions.csv"));
        await using var content = new MemoryStream(Encoding.UTF8.GetBytes(csv));
        var key = await files.SaveAsync(started.InstanceId, "contributionsFile", content, "contributions.csv");
        var file = new ServiceRequestFileReference { StorageKey = key, OriginalFileName = "contributions.csv", ContentType = "text/csv", SizeBytes = csv.Length };
        engine.Advance(started.InstanceId, Tenant, User, DataTeam, "submit", started.StateVersion, new Dictionary<string, object?> { ["contributionsFile"] = file });
        var review = engine.GetCurrent("contributions-batch", Tenant, User, DataTeam, started.InstanceId);

        JsonSerializer.Serialize(review.Render).Should().Contain("TARGET_RECORD_SET_UNBOUND");

        await datasets.ApplyCorrectionAsync(review.InstanceId, Dataset(review), "R6", new Dictionary<string, string?> { ["nino"] = "QQ123458C" }, User);
        await datasets.ApplyCorrectionAsync(review.InstanceId, Dataset(review), "R7", new Dictionary<string, string?> { ["payDate"] = "28/02/2026" }, User);
        await datasets.ApplyCorrectionAsync(review.InstanceId, Dataset(review), "R8", new Dictionary<string, string?> { ["pensionablePay"] = "2750.00" }, User);
        await datasets.ApplyCorrectionAsync(review.InstanceId, Dataset(review), "R9", new Dictionary<string, string?> { ["basis"] = "F" }, User);
        engine.Advance(review.InstanceId, Tenant, User, DataTeam, "recheck", review.StateVersion, null);
        var clean = engine.GetCurrent("contributions-batch", Tenant, User, DataTeam, review.InstanceId);
        engine.Advance(clean.InstanceId, Tenant, User, DataTeam, "commit", clean.StateVersion, null).Problems.Should().BeEmpty();
        var rejected = engine.GetCurrent("contributions-batch", Tenant, User, DataTeam, clean.InstanceId);

        rejected.Render!.StateDisplayName.Should().Be("The file could not be checked");
        JsonSerializer.Serialize(rejected.Render).Should().Contain("TARGET_RECORD_SET_UNBOUND");
    }

    private static string Dataset(ServiceRequestResponseEnvelope envelope) =>
        envelope.Render!.Components.Single(component => component.DatasetId is not null).DatasetId!;
}
