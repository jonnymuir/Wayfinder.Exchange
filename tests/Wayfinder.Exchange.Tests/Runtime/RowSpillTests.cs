using AwesomeAssertions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Tests.Runtime;

/// <summary>A large run keeps its rows on disk: they read back exactly as written, and the folder goes with the run.</summary>
public class RowSpillTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 7, 9, 30, 0, TimeSpan.FromHours(1));

    private static SimulatedRow Row(string key, IReadOnlyDictionary<string, object?> values) => new(
        key, 2, RowStatus.Warning, "members!R2", values,
        [new SimulationIssue("PATTERN_MISMATCH", IssueSeverity.Error, "Does not match.", "memberNo", "members!A2", "J1"), new SimulationIssue("RULE", IssueSeverity.Warning, "A rule.")],
        [new SourceCorrection(key, "memberNo", null, "data.officer", At)]);

    [Fact]
    public void Every_kind_of_value_reads_back_as_the_same_type_and_text_in_the_same_order()
    {
        var values = new OrderedDictionary<string, object?>(StringComparer.Ordinal)
        {
            ["amount"] = 45.00m,
            ["name"] = "Ada",
            ["blank"] = null,
            ["active"] = true,
            ["lapsed"] = false,
            ["born"] = new DateOnly(1990, 5, 3),
            ["count"] = 3,
            ["big"] = 9_000_000_000L,
            ["ratio"] = 0.5d,
            ["at"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            ["stamp"] = At,
            ["id"] = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"),
            ["list"] = new List<object?> { 1m, "two", null },
            ["parent"] = new Dictionary<string, object?> { ["surname"] = "Fenwick" },
        };
        using var folder = new SpillFolder();
        using var spill = new RowSpill<SimulatedRow>(SimulatedRowCodec.Instance, folder);
        var row = Row("members!R2", values);

        spill.Add(row);
        var read = spill.Read().Single();

        read.Should().BeEquivalentTo(row, options => options.WithStrictOrdering());
        read.Values.Keys.Should().Equal(values.Keys);
        ((decimal)read.Values["amount"]!).ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be("45.00");
        read.Values.Values.Select(v => v?.GetType()).Should().Equal(values.Values.Select(v => v?.GetType() == typeof(Dictionary<string, object?>) ? typeof(OrderedDictionary<string, object?>) : v?.GetType()));
    }

    [Fact]
    public void A_value_of_a_type_a_run_cannot_keep_is_refused_rather_than_changed()
    {
        using var folder = new SpillFolder();
        using var spill = new RowSpill<SimulatedRow>(SimulatedRowCodec.Instance, folder);

        FluentActions.Invoking(() => spill.Add(Row("members!R2", new Dictionary<string, object?> { ["span"] = TimeSpan.FromDays(1) })))
            .Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void Rows_read_back_in_the_order_written_as_many_times_as_needed()
    {
        using var folder = new SpillFolder();
        using var spill = new RowSpill<SimulatedRow>(SimulatedRowCodec.Instance, folder);
        foreach (var n in Enumerable.Range(1, 1000))
        {
            spill.Add(Row($"members!R{n}", new Dictionary<string, object?> { ["n"] = (decimal)n }));
        }

        spill.Read().Select(row => row.RowKey).Should().Equal(Enumerable.Range(1, 1000).Select(n => $"members!R{n}"));
        spill.Read().Should().HaveCount(1000);
    }

    [Fact]
    public void The_folder_and_everything_in_it_is_removed_with_the_run()
    {
        var folder = new SpillFolder();
        File.WriteAllText(folder.NewFile(), "rows");

        folder.Dispose();

        Directory.Exists(folder.Path).Should().BeFalse();
    }

    [Fact]
    public void Duplicate_keys_found_through_bucket_files_are_the_same_groups_in_source_order_as_in_memory()
    {
        using var folder = new SpillFolder();
        var inMemory = new DuplicateKeys(folder);
        var onDisk = new DuplicateKeys(folder, memoryLimit: 3);
        var keys = new[] { "R1", "R2", "R1", "R3", "R2", "R4", "R1", "R5" };
        for (var i = 0; i < keys.Length; i++)
        {
            var row = new KeyedRow($"payments!R{i + 2}", i + 2, $" {keys[i]}");
            inMemory.Add(keys[i], row);
            onDisk.Add(keys[i], row);
        }

        static IEnumerable<string> Described(DuplicateKeys keys) => keys.Groups().Select(g => string.Join(" ", g.Select(r => $"{r.RowKey}={r.Raw}")));
        Described(inMemory).Should().Equal("payments!R2= R1 payments!R4= R1 payments!R8= R1", "payments!R3= R2 payments!R6= R2");
        Described(onDisk).Should().BeEquivalentTo(Described(inMemory));
    }
}
