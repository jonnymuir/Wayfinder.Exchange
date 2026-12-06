using FluentAssertions;
using Wayfinder.Exchange.Cli;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Tests.Onboarding;

/// <summary>
/// Phase 5's "done when": the juggling club's extract runs from one command, its overrides apply by
/// business key, its controls reconcile, and the output is byte-identical every time.
/// </summary>
public class OnboardingTests
{
    private static readonly string Folder = Path.Combine("examples", "juggling-club");
    private static readonly string Package = Path.Combine(Folder, "onboarding.yaml");
    private static readonly OnboardingInputs Inputs = OnboardingFolder.Load(Package);

    internal sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
    }

    private static OnboardingRun Run(string? packageYaml = null, IReadOnlyList<ExtractFile>? files = null) =>
        OnboardingRunner.Run(packageYaml ?? Inputs.PackageYaml, Inputs.BlueprintYaml, files ?? Inputs.Files, new FixedClock());

    private static string WithoutOverrides(string yaml) => yaml[..yaml.IndexOf("overrides:", StringComparison.Ordinal)] + yaml[yaml.IndexOf("controls:", StringComparison.Ordinal)..];

    [Fact]
    public void The_cli_runs_the_package_and_writes_exactly_the_committed_result_and_run_record()
    {
        var output = Directory.CreateTempSubdirectory("exchange-run").FullName;
        using var stdout = new StringWriter();

        var exit = CliApp.Run(["run", Package, "--out", output], stdout, TextWriter.Null, new FixedClock());

        exit.Should().Be(CliApp.Ok, stdout.ToString());
        File.ReadAllText(Path.Combine(output, "result.json")).Should().Be(File.ReadAllText(Path.Combine(Folder, "expected-result.json")));
        File.ReadAllText(Path.Combine(output, "run.json")).Should().Be(File.ReadAllText(Path.Combine(Folder, "expected-run.json")));
        stdout.ToString().Should().Contain("control Subscriptions received: 495.00, reconciled");
    }

    [Fact]
    public void Without_its_overrides_the_run_holds_the_bad_members_and_the_controls_say_by_how_much()
    {
        var record = Run(WithoutOverrides(Inputs.PackageYaml)).Record;

        record.Passed.Should().BeFalse();
        record.IssuesByCode.Keys.Should().Contain(["BORN_BEFORE_1900", "UNMAPPED_CODE", "INVALID_DECIMAL"]);
        record.Controls.Single(c => c.Name == "Members in OldClub").Difference.Should().Be(-3);
        record.Controls.Single(c => c.Name == "Subscriptions received").Actual.Should().Be(315.00m);
    }

    [Fact]
    public void An_override_follows_its_business_key_into_a_re_sorted_extract_and_names_who_decided_it()
    {
        var members = Inputs.Files.Single(f => f.Name == "members").Snapshot.Sheets[0];
        var reversed = new RawBatchSnapshot("re-sorted", [members with { Rows = [members.Rows[0], .. members.Rows.Skip(1).Reverse().Select((row, i) => row with { RowNumber = i + 2 })] }]);
        var files = Inputs.Files.Select(f => f.Name == "members" ? new ExtractFile("members", reversed) : f).ToList();

        var run = Run(files: files);

        run.Record.Passed.Should().BeTrue();
        var dev = run.Plan.Records.Single(r => r.Key == "JC0004");
        dev.Values["dateOfBirth"].Should().Be(new DateOnly(1987, 2, 14));
        dev.SourceRow.Should().Be("members!R8", "the extract was re-sorted, so JC0004 moved");
        dev.Corrections.Should().ContainSingle(c => c.CorrectedBy == "data.officer" && c.CorrectedAt == new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void An_override_whose_key_the_extract_no_longer_has_is_reported_and_the_run_does_not_pass()
    {
        var record = Run(Inputs.PackageYaml.Replace("key: JC0004", "key: JC9999", StringComparison.Ordinal)).Record;

        record.PackageIssues.Should().ContainSingle().Which.Code.Should().Be("OVERRIDE_KEY_NOT_FOUND");
        record.Passed.Should().BeFalse();
    }

    [Fact]
    public void A_package_that_does_not_fit_its_blueprint_reports_every_problem_before_running()
    {
        var broken = Inputs.PackageYaml
            .Replace("  payments: extract/payments.csv\n", "", StringComparison.Ordinal)
            .Replace("recordSet: members\n    key: JC0007", "recordSet: addresses\n    key: JC0007", StringComparison.Ordinal)
            .Replace("    rows: 10\n  - name: Addresses", "  - name: Addresses", StringComparison.Ordinal);

        FluentActions.Invoking(() => Run(broken)).Should().Throw<InvalidOnboardingPackageException>()
            .Which.Diagnostics.Select(d => d.Code).Should().BeEquivalentTo(["PACKAGE_SOURCE_UNKNOWN", "OVERRIDE_RECORD_SET_UNKEYED", "OVERRIDE_COLUMN_UNKNOWN", "CONTROL_INVALID"]);
    }

    [Fact]
    public void A_package_cannot_read_a_file_outside_its_own_folder()
    {
        var folder = Directory.CreateTempSubdirectory("exchange-package").FullName;
        File.WriteAllText(Path.Combine(folder, "onboarding.yaml"), "key: p\nversion: 1\nfiles:\n  secrets: ../outside.csv\nblueprint: mapping.yaml\n");

        FluentActions.Invoking(() => OnboardingFolder.Load(Path.Combine(folder, "onboarding.yaml")))
            .Should().Throw<SourceReadException>().Which.Code.Should().Be("PACKAGE_PATH_OUTSIDE");
    }
}
