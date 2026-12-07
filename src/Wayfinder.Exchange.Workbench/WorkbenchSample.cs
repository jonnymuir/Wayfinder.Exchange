using Wayfinder.Exchange.Onboarding;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// What a view of a sample says differently: how many members it holds of how many, and no control totals or
/// reconciliations, which count the whole extract and are checked by a full run. It passes when the sample ran,
/// fits, and its worked examples hold.
/// </summary>
internal static class WorkbenchSample
{
    public static WorkbenchView Of(WorkbenchView view, RunRecord record, SampledExtract? sample)
    {
        if (sample is null)
        {
            return view;
        }

        var sampled = SampledExtract.Record(record);
        return view with
        {
            Onboarding = view.Onboarding with { Passed = sampled.Passed },
            Checks = sampled.Checks,
            Sample = new SampleView(sample.Members, sample.Of),
        };
    }
}
