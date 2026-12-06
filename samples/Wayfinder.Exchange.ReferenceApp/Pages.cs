using System.Globalization;
using System.Text;
using Wayfinder.Exchange.Targets;
using Wayfinder.Rendering.GovUk;

namespace Wayfinder.Exchange.ReferenceApp;

/// <summary>The app's own two pages: where to start, and what the mock target now holds.</summary>
internal static class Pages
{
    public static string Home() => PageShell.Render("Home", """
        <h1 class="govuk-heading-xl">Wayfinder Exchange</h1>
        <p class="govuk-body">Submit a payroll provider's monthly contributions file. Wayfinder Exchange checks every row against
        the agreed format, you review and correct only the rows that need attention, and the clean records are committed.</p>
        <a href="/data-team/contributions/new" role="button" draggable="false" class="govuk-button govuk-button--start" data-module="govuk-button">Submit a contributions file</a>
        <ul class="govuk-list">
          <li><a class="govuk-link" href="/data-team/queue">Data team queue</a></li>
          <li><a class="govuk-link" href="/target">What has been committed</a></li>
        </ul>
        """);

    public static string Target(IReadOnlyList<TargetRecord> records)
    {
        var rows = new StringBuilder();
        foreach (var record in records)
        {
            var values = string.Join(", ", record.Values.Select(pair => $"{pair.Key}: {Text(pair.Value)}"));
            var corrections = string.Join("; ", record.Corrections.Select(c => $"{c.Column} set to {c.Value} by {c.CorrectedBy}"));
            rows.Append(CultureInfo.InvariantCulture, $"""
                <tr class="govuk-table__row">
                  <td class="govuk-table__cell">{GovUk.Esc(record.Key)}</td>
                  <td class="govuk-table__cell">{GovUk.Esc(values)}</td>
                  <td class="govuk-table__cell">{GovUk.Esc(record.SourceRow)}</td>
                  <td class="govuk-table__cell">{GovUk.Esc(corrections)}</td>
                </tr>
                """);
        }

        var body = records.Count == 0
            ? """<p class="govuk-body">Nothing has been committed yet.</p>"""
            : $"""
                <table class="govuk-table">
                  <caption class="govuk-table__caption govuk-table__caption--m">{records.Count.ToString(CultureInfo.InvariantCulture)} records</caption>
                  <thead class="govuk-table__head"><tr class="govuk-table__row">
                    <th scope="col" class="govuk-table__header">Key</th><th scope="col" class="govuk-table__header">Values</th>
                    <th scope="col" class="govuk-table__header">Source row</th><th scope="col" class="govuk-table__header">Corrected</th>
                  </tr></thead>
                  <tbody class="govuk-table__body">{rows}</tbody>
                </table>
                """;
        return PageShell.Render("What has been committed", $"""<h1 class="govuk-heading-l">What has been committed</h1>{body}""");
    }

    private static string Text(object? value) => value switch
    {
        null => "",
        DateOnly date => date.ToString("d MMMM yyyy", CultureInfo.GetCultureInfo("en-GB")),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}
