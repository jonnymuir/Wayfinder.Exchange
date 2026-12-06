using FluentAssertions;
using Wayfinder.Exchange.Cli;

namespace Wayfinder.Exchange.Tests.Cli;

public sealed class CliAppTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("exchange-cli-").FullName;
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public void Dispose()
    {
        Directory.Delete(_dir, recursive: true);
        _out.Dispose();
        _err.Dispose();
    }

    private string WriteFile(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private int Run(params string[] args) => CliApp.Run(args, _out, _err);

    private const string Blueprint = """
        key: k
        version: 1
        recordSets:
          - key: rows
            columns: [{ key: a, header: A, type: Integer }]
        """;

    [Fact]
    public void Validate_accepts_a_valid_blueprint()
    {
        Run("validate", WriteFile("b.yaml", Blueprint)).Should().Be(CliApp.Ok);
        _out.ToString().Should().Contain("The blueprint is valid.");
    }

    [Fact]
    public void Validate_lists_every_problem_with_its_code_and_path()
    {
        Run("validate", WriteFile("b.yaml", "key: ''\nversion: 0\n")).Should().Be(CliApp.Failed);

        _out.ToString().Should().Contain("KEY_MISSING at key").And.Contain("VERSION_INVALID at version").And.Contain("NO_RECORD_SETS");
    }

    [Fact]
    public void Simulate_prints_the_result_and_succeeds_when_rows_need_attention()
    {
        Run("simulate", WriteFile("s.csv", "A\n1\nx\n"), WriteFile("b.yaml", Blueprint)).Should().Be(CliApp.Ok);

        _out.ToString().Should().Contain("\"status\": \"Completed\"").And.Contain("INVALID_INTEGER");
    }

    [Fact]
    public void Simulate_fails_when_the_batch_is_rejected()
    {
        Run("simulate", WriteFile("s.csv", "B\n1\n"), WriteFile("b.yaml", Blueprint)).Should().Be(CliApp.Failed);
    }

    [Fact]
    public void Simulate_reports_an_invalid_blueprint_instead_of_running_it()
    {
        Run("simulate", WriteFile("s.csv", "A\n1\n"), WriteFile("b.yaml", "key: k\nversion: 1\n")).Should().Be(CliApp.Failed);

        _out.ToString().Should().Contain("NO_RECORD_SETS");
    }

    [Fact]
    public void Simulate_reports_an_unreadable_file_with_its_reason_code()
    {
        Run("simulate", WriteFile("s.xlsx", "not a workbook"), WriteFile("b.yaml", Blueprint)).Should().Be(CliApp.Failed);

        _err.ToString().Should().StartWith("NOT_A_WORKBOOK:");
    }

    [Fact]
    public void An_unsupported_file_type_is_a_usage_error()
    {
        Run("simulate", WriteFile("s.json", "{}"), WriteFile("b.yaml", Blueprint)).Should().Be(CliApp.Usage);

        _err.ToString().Should().Contain("Unsupported source file type '.json'");
        _out.ToString().Should().BeEmpty();
    }

    [Fact]
    public void Unknown_arguments_print_usage()
    {
        Run("transform", "x").Should().Be(CliApp.Usage);

        _err.ToString().Should().Contain("Usage:");
    }
}
