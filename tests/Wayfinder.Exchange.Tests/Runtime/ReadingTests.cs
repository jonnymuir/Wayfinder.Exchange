using AwesomeAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>How a source profile reads each cell: typed exactly, checked for blank, pattern and lookup, never coerced.</summary>
public class ReadingTests
{
    private static string Source(string columns, string headerRow = "") => $$"""
        key: people
        version: 1
        files:
          people:
        {{headerRow}}
            columns:
        {{columns}}
        lookups:
          gender: { M: Male, F: Female }
        """;

    private static SimulationResult Read(string columns, string csv, string headerRow = "") => Onboard.Read(Source(columns, headerRow), ("people", csv));

    private static SimulatedRow OnlyRow(string columns, string csv) => Read(columns, csv).RecordSets.Single().Rows.Single();

    [Fact]
    public void A_clean_row_has_typed_values_in_column_order()
    {
        var row = OnlyRow(
            """
                  name:   { header: Name }
                  age:    { header: Age, type: Integer }
                  pay:    { header: Pay, type: Decimal }
                  active: { header: Active, type: Boolean }
                  born:   { header: Born, type: Date, formats: [dd/MM/yyyy] }
            """,
            "Name,Age,Pay,Active,Born\n Ann ,42,1234.50,TRUE,05/11/1983\n");

        row.Status.Should().Be(RowStatus.Clean);
        row.Values.Should().Equal(new Dictionary<string, object?>
        {
            ["name"] = " Ann ",
            ["age"] = 42m,
            ["pay"] = 1234.50m,
            ["active"] = true,
            ["born"] = new DateOnly(1983, 11, 5),
        });
    }

    [Theory]
    [InlineData("Integer", "", "4.0", "INVALID_INTEGER")]
    [InlineData("Decimal", "", "1,000", "INVALID_DECIMAL")]
    [InlineData("Decimal", "", "£12", "INVALID_DECIMAL")]
    [InlineData("Boolean", "", "Y", "INVALID_BOOLEAN")]
    [InlineData("Date", ", formats: [dd/MM/yyyy]", "31/02/2026", "INVALID_DATE")]
    [InlineData("Date", ", formats: [dd/MM/yyyy, MM/dd/yyyy]", "03/04/2026", "AMBIGUOUS_DATE")]
    public void A_value_that_does_not_fit_its_type_exactly_is_an_error_at_its_cell(string type, string formats, string raw, string code)
    {
        var row = OnlyRow($"      id: {{ header: Id }}\n      v: {{ header: V, type: {type}{formats} }}", $"Id,V\n1,\"{raw}\"\n");

        row.Status.Should().Be(RowStatus.Error);
        row.Issues.Single().Should().BeEquivalentTo(new { Code = code, Column = "v", Cell = "people!B2", RawValue = raw, Severity = IssueSeverity.Error });
        row.Values["v"].Should().BeNull();
    }

    [Fact]
    public void Dates_that_agree_under_several_formats_are_not_ambiguous()
    {
        OnlyRow("      d: { header: D, type: Date, formats: [dd/MM/yyyy, MM/dd/yyyy] }", "D\n04/04/2026\n").Values["d"].Should().Be(new DateOnly(2026, 4, 4));
    }

    [Theory]
    [InlineData("45382", 2024, 3, 31)]
    [InlineData("61", 1900, 3, 1)]
    public void Workbook_serial_dates_convert_exactly(string serial, int year, int month, int day)
    {
        OnlyRow("      d: { header: D, type: Date, formats: [excel-serial] }", $"D\n{serial}\n").Values["d"].Should().Be(new DateOnly(year, month, day));
    }

    [Fact]
    public void Serial_dates_before_march_1900_are_refused_because_they_cannot_be_exact()
    {
        OnlyRow("      d: { header: D, type: Date, formats: [excel-serial] }", "D\n60\n").Codes().Should().Equal("INVALID_DATE");
    }

    [Fact]
    public void A_blank_value_is_an_error_unless_the_column_is_not_required()
    {
        var row = OnlyRow("      a: { header: A }\n      b: { header: B, required: false }\n      c: { header: C }", "A,B,C\n  ,,x\n");

        row.Issues.Single().Should().BeEquivalentTo(new { Code = "REQUIRED_MISSING", Cell = "people!A2" });
        row.Values["b"].Should().BeNull();
    }

    [Fact]
    public void A_pattern_is_checked_against_the_raw_value()
    {
        OnlyRow("      ref: { header: Ref, pattern: '^M[0-9]{3}$' }", "Ref\nM12\n").Codes().Should().Equal("PATTERN_MISMATCH");
    }

    [Fact]
    public void A_lookup_translates_codes_before_typing()
    {
        OnlyRow("      g: { header: G, lookup: gender }", "G\nF\n").Values["g"].Should().Be("Female");
    }

    [Fact]
    public void A_code_the_lookup_does_not_hold_is_an_error_on_the_row()
    {
        var row = OnlyRow("      g: { header: G, lookup: gender }", "G\nX\n");

        row.Status.Should().Be(RowStatus.Error);
        row.Issues.Single().Should().BeEquivalentTo(new { Code = "UNMAPPED_CODE", Cell = "people!A2", RawValue = "X" });
    }

    [Fact]
    public void A_missing_header_rejects_the_extract_before_any_row_is_read()
    {
        var result = Read("      a: { header: A }\n      b: { header: B }", "A,C\n1,2\n");

        result.Status.Should().Be(BatchStatus.Rejected);
        result.BatchIssues.Single().Should().BeEquivalentTo(new { Code = "HEADER_NOT_FOUND", Cell = "people!R1" });
        result.RecordSets.Should().BeEmpty();
    }

    [Fact]
    public void Rows_above_the_header_row_and_blank_rows_are_skipped()
    {
        var result = Read("      a: { header: A }", "Report title\nPeriod: March\nA\n1\n,\n2\n", headerRow: "    headerRow: 3");

        result.RecordSets.Single().Rows.Select(r => r.RowKey).Should().Equal("people!R4", "people!R6");
    }
}
