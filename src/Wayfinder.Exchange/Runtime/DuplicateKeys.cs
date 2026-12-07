using System.Text;

namespace Wayfinder.Exchange.Runtime;

/// <summary>A keyed row as duplicates are looked for: its row key and number, and the raw text of its key cell.</summary>
internal readonly record struct KeyedRow(string RowKey, int RowNumber, string? Raw);

/// <summary>
/// Finds the business keys a record set has more than once. Keys are held in memory up to a limit; past it,
/// in a large run, every key is written to one of a fixed number of bucket files by a hash of its text, so
/// rows sharing a key share a bucket, and each bucket is read back on its own. Memory then depends on the
/// size of one bucket, not on the rows. Either way, each group of rows sharing a key comes back in source order.
/// </summary>
internal sealed class DuplicateKeys(SpillFolder? folder, int memoryLimit = DuplicateKeys.DefaultMemoryLimit)
{
    public const int DefaultMemoryLimit = 2_000_000;
    private const int Buckets = 256;

    private Dictionary<string, List<KeyedRow>>? _memory = new(StringComparer.Ordinal);
    private BinaryWriter[]? _buckets;
    private string[]? _paths;
    private int _count;

    public void Add(string key, KeyedRow row)
    {
        if (_memory is not null)
        {
            if (!_memory.TryGetValue(key, out var rows))
            {
                _memory[key] = rows = [];
            }

            rows.Add(row);
            if (++_count > memoryLimit && folder is not null)
            {
                Spill();
            }

            return;
        }

        Write(key, row);
    }

    /// <summary>The rows of every group of rows sharing a key, each group in source order.</summary>
    public IEnumerable<IReadOnlyList<KeyedRow>> Groups()
    {
        if (_memory is not null)
        {
            return _memory.Values.Where(rows => rows.Count > 1);
        }

        foreach (var bucket in _buckets!)
        {
            bucket.Dispose();
        }

        return _paths!.SelectMany(ReadBucket);
    }

    private void Spill()
    {
        _paths = [.. Enumerable.Range(0, Buckets).Select(_ => folder!.NewFile())];
        _buckets = [.. _paths.Select(path => new BinaryWriter(new BufferedStream(new FileStream(path, FileMode.CreateNew, FileAccess.Write), 1 << 14)))];
        var held = _memory!;
        _memory = null;
        foreach (var (key, rows) in held)
        {
            rows.ForEach(row => Write(key, row));
        }
    }

    private void Write(string key, KeyedRow row)
    {
        var bucket = _buckets![Bucket(key)];
        bucket.Write(key);
        bucket.Write(row.RowKey);
        bucket.Write(row.RowNumber);
        ValueCodec.WriteText(bucket, row.Raw);
    }

    private static IEnumerable<IReadOnlyList<KeyedRow>> ReadBucket(string path)
    {
        var groups = new Dictionary<string, List<KeyedRow>>(StringComparer.Ordinal);
        using (var reader = new BinaryReader(new BufferedStream(new FileStream(path, FileMode.Open, FileAccess.Read), 1 << 16)))
        {
            while (reader.BaseStream.Position < reader.BaseStream.Length)
            {
                var key = reader.ReadString();
                if (!groups.TryGetValue(key, out var rows))
                {
                    groups[key] = rows = [];
                }

                rows.Add(new KeyedRow(reader.ReadString(), reader.ReadInt32(), ValueCodec.ReadText(reader)));
            }
        }

        File.Delete(path);
        return groups.Values.Where(rows => rows.Count > 1);
    }

    /// <summary>A stable hash of the key's text (FNV-1a), so the same key always goes to the same bucket.</summary>
    private static int Bucket(string key)
    {
        var hash = 2166136261u;
        foreach (var b in Encoding.UTF8.GetBytes(key))
        {
            hash = (hash ^ b) * 16777619u;
        }

        return (int)(hash % Buckets);
    }
}
