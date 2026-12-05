using FluentAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Tests.Support;

namespace Wayfinder.Exchange.Tests.Runtime;

public class RowMappingTests
{
    private static string Blueprint(string columns, string extra = "") => $$"""
        key: people
        version: 1
        lookups:
          gender: { values: { M: Male, F: Female } }
        recordSets:
          - key: people
            columns:
        {{columns}}
        {{extra}}
        """;

    private static SimulatedRow OnlyRow(string columns, string csv, string extra = "") =>
        Simulate.Csv(Blueprint(columns, extra), csv).RecordSets.Single().Rows.Single();

    [Fact]
    public void A_clean_row_has_typed_values_in_column_order()
    {
        var row = OnlyRow(
            """
                  - { key: name, header: Name }
                  - { key: age, header: Age, type: Integer }
                  - { key: pay, header: Pay, type: Decimal }
                  - { key: active, header: Active, type: Boolean }
                  - { key: born, header: Born, type: Date, formats: [dd/MM/yyyy] }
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
        var row = OnlyRow($"      - {{ key: id, header: Id }}\n      - {{ key: v, header: V, type: {type}{formats} }}", $"Id,V\n1,\"{raw}\"\n");

        row.Status.Should().Be(RowStatus.Error);
        row.Issues.Single().Should().BeEquivalentTo(new { Code = code, Column = "v", Cell = "B2", RawValue = raw, Severity = IssueSeverity.Error });
        row.Values["v"].Should().BeNull();
    }

    [Fact]
    public void Dates_that_agree_under_several_formats_are_not_ambiguous()
    {
        var row = OnlyRow("      - { key: d, header: D, type: Date, formats: [dd/MM/yyyy, MM/dd/yyyy] }", "D\n04/04/2026\n");

        row.Values["d"].Should().Be(new DateOnly(2026, 4, 4));
    }

    [Theory]
    [InlineData("45382", 2024, 3, 31)]
    [InlineData("61", 1900, 3, 1)]
    public void Workbook_serial_dates_convert_exactly(string serial, int year, int month, int day)
    {
        var row = OnlyRow("      - { key: d, header: D, type: Date, formats: [excel-serial] }", $"D\n{serial}\n");

        row.Values["d"].Should().Be(new DateOnly(year, month, day));
    }

    [Fact]
    public void Serial_dates_before_march_1900_are_refused_because_they_cannot_be_exact()
    {
        OnlyRow("      - { key: d, header: D, type: Date, formats: [excel-serial] }", "D\n60\n").Codes().Should().Equal("INVALID_DATE");
    }

    [Fact]
    public void A_blank_required_value_is_an_error_and_a_blank_optional_one_is_null()
    {
        var row = OnlyRow("      - { key: a, header: A, required: true }\n      - { key: b, header: B }\n      - { key: c, header: C }", "A,B,C\n  ,,x\n");

        row.Issues.Single().Should().BeEquivalentTo(new { Code = "REQUIRED_MISSING", Cell = "A2" });
        row.Values["b"].Should().BeNull();
    }

    [Fact]
    public void A_pattern_is_checked_against_the_raw_value()
    {
        OnlyRow("      - { key: ref, header: Ref, pattern: '^M[0-9]{3}$' }", "Ref\nM12\n").Codes().Should().Equal("PATTERN_MISMATCH");
    }

    [Fact]
    public void A_lookup_translates_codes_before_typing()
    {
        OnlyRow("      - { key: g, header: G, lookup: gender }", "G\nF\n").Values["g"].Should().Be("Female");
    }

    [Fact]
    public void An_unmapped_code_quarantines_the_row_by_default()
    {
        OnlyRow("      - { key: g, header: G, lookup: gender }", "G\nX\n").Codes().Should().Equal("UNMAPPED_CODE");
    }

    [Fact]
    public void A_default_fallback_uses_the_default_and_says_so()
    {
        var row = OnlyRow("      - { key: g, header: G, lookup: gender, onUnmapped: Default, default: Unknown }", "G\nX\n");

        row.Status.Should().Be(RowStatus.Warning);
        row.Codes().Should().Equal("LOOKUP_DEFAULTED");
        row.Values["g"].Should().Be("Unknown");
    }

    [Fact]
    public void A_fail_fallback_rejects_the_whole_batch()
    {
        var result = Simulate.Csv(Blueprint("      - { key: g, header: G, lookup: gender, onUnmapped: Fail }"), "G\nM\nX\n");

        result.Status.Should().Be(BatchStatus.Rejected);
        result.BatchIssues.Single().Should().BeEquivalentTo(new { Code = "UNMAPPED_CODE", Cell = "R3" });
    }

    [Fact]
    public void Derived_values_use_the_calculation_language_in_order()
    {
        var row = OnlyRow(
            "      - { key: pay, header: Pay, type: Decimal }",
            "Pay\n1000\n",
            "    derived:\n      - { key: annual, expression: pay * 12 }\n      - { key: monthlyShare, expression: 'round(annual / 52, 2)' }");

        row.Values["annual"].Should().Be(12000m);
        row.Values["monthlyShare"].Should().Be(230.77m);
    }

    [Fact]
    public void A_failing_rule_reports_its_own_code_and_severity()
    {
        const string rules = """
                rules:
                  - { code: TOO_YOUNG, assert: age >= 16, message: Under 16. }
                  - { code: UNUSUAL_AGE, assert: age < 10, message: Check the age., severity: Warning }
            """;

        OnlyRow("      - { key: age, header: Age, type: Integer }", "Age\n12\n", rules).Codes().Should().Equal("TOO_YOUNG", "UNUSUAL_AGE");
        OnlyRow("      - { key: age, header: Age, type: Integer }", "Age\n70\n", rules).Status.Should().Be(RowStatus.Warning);
    }

    [Fact]
    public void Blank_values_skip_rules_and_blank_out_derived_values()
    {
        var row = OnlyRow(
            "      - { key: pay, header: Pay, type: Decimal }\n      - { key: id, header: Id }",
            "Pay,Id\n,1\n",
            "    derived:\n      - { key: annual, expression: pay * 12 }\n    rules:\n      - { code: LOW, assert: pay > 100, message: Low. }");

        row.Status.Should().Be(RowStatus.Clean);
        row.Values["annual"].Should().BeNull();
    }

    [Fact]
    public void An_expression_that_cannot_be_evaluated_is_an_error_not_a_crash()
    {
        var row = OnlyRow(
            "      - { key: pay, header: Pay, type: Decimal }",
            "Pay\n0\n",
            "    derived:\n      - { key: inverse, expression: 1 / pay }");

        row.Issues.Single().Should().BeEquivalentTo(new { Code = "EXPRESSION_FAILED", Column = "inverse" });
    }

    [Fact]
    public void A_missing_header_rejects_the_batch_before_any_row_is_read()
    {
        var result = Simulate.Csv(Blueprint("      - { key: a, header: A }\n      - { key: b, header: B }"), "A,C\n1,2\n");

        result.Status.Should().Be(BatchStatus.Rejected);
        result.BatchIssues.Single().Should().BeEquivalentTo(new { Code = "HEADER_NOT_FOUND", Cell = "R1" });
        result.RecordSets.Should().BeEmpty();
    }

    [Fact]
    public void Rows_above_the_header_row_and_blank_rows_are_skipped()
    {
        var yaml = Blueprint("      - { key: a, header: A }").Replace("  - key: people\n", "  - key: people\n    source: { headerRow: 3 }\n", StringComparison.Ordinal);

        var result = Simulate.Csv(yaml, "Report title\nPeriod: March\nA\n1\n,\n2\n");

        result.RecordSets.Single().Rows.Select(r => r.RowKey).Should().Equal("R4", "R6");
    }

    [Fact]
    public void A_row_count_outside_the_bounds_rejects_the_batch()
    {
        var result = Simulate.Csv(Blueprint("      - { key: a, header: A }", "    minRows: 3"), "A\n1\n2\n");

        result.Status.Should().Be(BatchStatus.Rejected);
        result.BatchIssues.Single().Code.Should().Be("ROW_COUNT_OUT_OF_RANGE");
    }
}
