using System.Text;
using System.Text.Json;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Target rows matched by table and key across two results, read a row at a time. Each row goes to one of a
/// number of bucket files by a hash of its table and key, so a row and its counterpart share a bucket, and
/// buckets are compared one at a time: memory depends on one bucket, not on the rows. The changes listed are
/// the first in table order, then each table's rows in the earlier result's order, then rows only the later
/// result has, in its order.
/// </summary>
internal static class RunRows
{
    private const long BytesPerBucket = 32L << 20;

    /// <summary>One target row as compared: where it is, its key, status, source row and values as text.</summary>
    private sealed record Entry(int Table, string Key, int Occurrence, int Position, string? Status, string? SourceRow, List<(string Column, string? Text)> Values);

    /// <summary>Where a change comes in the list: its table, whether only the later result has the row, and the row's position.</summary>
    private readonly record struct Order(int Table, int OnlyAfter, int Position) : IComparable<Order>
    {
        public int CompareTo(Order other) => (Table, OnlyAfter, Position).CompareTo((other.Table, other.OnlyAfter, other.Position));
    }

    /// <returns>The first <paramref name="max"/> changes in order, and how many there are in all.</returns>
    public static (List<RowChange> Listed, int Total) Compare(Stream before, Stream after, int max)
    {
        using var folder = new SpillFolder();
        var buckets = (int)Math.Clamp((Length(before) + Length(after)) / BytesPerBucket, 1, 256);
        var tables = new Dictionary<string, int>(StringComparer.Ordinal);
        var beforeFiles = Partition(before, buckets, tables, folder);
        var afterFiles = Partition(after, buckets, tables, folder);
        var listed = new PriorityQueue<RowChange, Order>(Comparer<Order>.Create((x, y) => y.CompareTo(x)));
        var total = 0;
        var names = tables.OrderBy(t => t.Value).Select(t => t.Key).ToList();
        for (var bucket = 0; bucket < buckets; bucket++)
        {
            foreach (var (order, change) in CompareBucket(beforeFiles[bucket], afterFiles[bucket], names))
            {
                total++;
                listed.Enqueue(change, order);
                if (listed.Count > max)
                {
                    listed.Dequeue();
                }
            }
        }

        var ordered = new List<(Order, RowChange)>();
        while (listed.TryDequeue(out var change, out var order))
        {
            ordered.Add((order, change));
        }

        return ([.. ordered.OrderBy(pair => pair.Item1).Select(pair => pair.Item2)], total);
    }

    private static long Length(Stream stream) => stream.CanSeek ? stream.Length : BytesPerBucket * 256;

    /// <summary>Writes each target row of a result to its bucket file, numbering tables as they are first met.</summary>
    private static string[] Partition(Stream result, int buckets, Dictionary<string, int> tables, SpillFolder folder)
    {
        var paths = Enumerable.Range(0, buckets).Select(_ => folder.NewFile()).ToArray();
        var writers = paths.Select(path => new BinaryWriter(new BufferedStream(File.Create(path), 1 << 14))).ToArray();
        var positions = new Dictionary<int, int>();
        var occurrences = new Dictionary<(int, string), int>();
        try
        {
            foreach (var (table, row) in ResultTargetRows.Read(result))
            {
                var index = tables.TryGetValue(table, out var known) ? known : tables[table] = tables.Count;
                var key = Text(row, "key") ?? "";
                var occurrence = occurrences[(index, key)] = occurrences.GetValueOrDefault((index, key)) + 1;
                var position = positions[index] = positions.GetValueOrDefault(index) + 1;
                Write(writers[Bucket(table, key, buckets)], new Entry(index, key, occurrence, position, Text(row, "status"), Text(row, "sourceRow"), Values(row)));
            }
        }
        finally
        {
            Array.ForEach(writers, writer => writer.Dispose());
        }

        return paths;
    }

    private static IEnumerable<(Order, RowChange)> CompareBucket(string beforePath, string afterPath, List<string> tables)
    {
        var before = ReadAll(beforePath).ToDictionary(e => (e.Table, e.Key, e.Occurrence));
        foreach (var after in ReadAll(afterPath))
        {
            if (before.Remove((after.Table, after.Key, after.Occurrence), out var earlier))
            {
                if (Change(tables[after.Table], earlier, after) is { } change)
                {
                    yield return (new Order(after.Table, 0, earlier.Position), change);
                }
            }
            else
            {
                yield return (new Order(after.Table, 1, after.Position), Change(tables[after.Table], null, after)!);
            }
        }

        foreach (var earlier in before.Values)
        {
            yield return (new Order(earlier.Table, 0, earlier.Position), Change(tables[earlier.Table], earlier, null)!);
        }
    }

    private static RowChange? Change(string table, Entry? before, Entry? after)
    {
        var either = (after ?? before)!;
        if (before is null || after is null)
        {
            return new RowChange(table, either.Key, either.SourceRow, before is null ? $"added ({after!.Status})" : $"removed (was {before.Status})", []);
        }

        var (b, a) = (before.Values.ToDictionary(v => v.Column, v => v.Text), after.Values.ToDictionary(v => v.Column, v => v.Text));
        var values = b.Keys.Union(a.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(column => new ValueChange(column, b.GetValueOrDefault(column), a.GetValueOrDefault(column)))
            .Where(change => change.Before != change.After).ToList();
        return before.Status == after.Status && values.Count == 0 ? null
            : new RowChange(table, either.Key, either.SourceRow, before.Status == after.Status ? "changed" : $"{before.Status} to {after.Status}", values);
    }

    /// <summary>A property's value as text, as the run files hold it: a string as itself, anything else as compact JSON, and nothing as null.</summary>
    private static string? Text(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => JsonSerializer.Serialize(element),
    };

    private static string? Text(JsonElement row, string property) => row.TryGetProperty(property, out var value) ? Text(value) : null;

    private static List<(string, string?)> Values(JsonElement row) =>
        row.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Object
            ? [.. values.EnumerateObject().Select(p => (p.Name, Text(p.Value)))]
            : [];

    private static void Write(BinaryWriter writer, Entry entry)
    {
        writer.Write(entry.Table);
        writer.Write(entry.Key);
        writer.Write(entry.Occurrence);
        writer.Write(entry.Position);
        ValueCodec.WriteText(writer, entry.Status);
        ValueCodec.WriteText(writer, entry.SourceRow);
        writer.Write(entry.Values.Count);
        foreach (var (column, text) in entry.Values)
        {
            writer.Write(column);
            ValueCodec.WriteText(writer, text);
        }
    }

    private static IEnumerable<Entry> ReadAll(string path)
    {
        using var reader = new BinaryReader(new BufferedStream(File.OpenRead(path), 1 << 16));
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            yield return new Entry(
                reader.ReadInt32(), reader.ReadString(), reader.ReadInt32(), reader.ReadInt32(), ValueCodec.ReadText(reader), ValueCodec.ReadText(reader),
                [.. Enumerable.Range(0, reader.ReadInt32()).Select(_ => (reader.ReadString(), ValueCodec.ReadText(reader)))]);
        }
    }

    /// <summary>A stable hash of a row's table and key (FNV-1a), so a row and its counterpart share a bucket.</summary>
    private static int Bucket(string table, string key, int buckets)
    {
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes($"{table}\n{key}"))
        {
            hash = (hash ^ b) * 16777619u;
        }

        return (int)(hash % (uint)buckets);
    }
}
