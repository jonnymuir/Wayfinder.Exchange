using System.Text.Json;
using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// What changed: since the run before the files last changed, every input, count, check and target row that moved;
/// and since the approved run, every input, count and check, which a full run is needed to compare.
/// </summary>
public sealed record ChangesView(RunComparison? SincePrevious, RunComparison? SinceApproved);

/// <summary>
/// The runs this workbench has shown, so each view can say what the last change did. A run counts as new only when
/// what it read is new: running the same files again keeps the comparison with the run before them. Previews and
/// refused changes are never remembered, since they were not written.
/// </summary>
internal sealed class WorkbenchChanges
{
    /// <summary>A result with no rows: the approved run keeps only its record, so rows are not compared with it.</summary>
    private const string NoRows = "{}";

    private (string Record, string Result)? _latest;
    private RunComparison? _sincePrevious;

    /// <summary>Remembers a run that was shown and says what changed since the one before it and since the approved run.</summary>
    public ChangesView Shown(RunRecord record, OnboardingResult result, bool sampled, string onboardingPath)
    {
        var json = record.ToJson();
        if (_latest is not { } latest)
        {
            _latest = (json, result.ToJson());
        }
        else if (RunComparison.InputsDiffer(latest.Record, json).Count > 0)
        {
            var now = result.ToJson();
            _sincePrevious = RunComparison.Compare(latest.Record, latest.Result, json, now);
            _latest = (json, now);
        }

        return new ChangesView(_sincePrevious, sampled ? null : SinceApproved(json, onboardingPath));
    }

    private static RunComparison? SinceApproved(string run, string onboardingPath)
    {
        var approved = WorkbenchApproval.PathFor(onboardingPath);
        if (!File.Exists(approved))
        {
            return null;
        }

        try
        {
            return RunComparison.Compare(File.ReadAllText(approved), NoRows, run, NoRows);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            // The approval view already says the approved file is not a run record.
            return null;
        }
    }
}
