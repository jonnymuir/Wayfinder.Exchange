using System.Security.Cryptography;
using System.Text;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// The keys of each target table's rows, for finding rows that share one: a load merges by key, so it could not
/// tell them apart. A table's keys are kept only while it is filled, as 128-bit hashes rather than text, and only
/// the keys rows share are kept after. A row with an error will not load, so its key is not counted.
/// </summary>
internal sealed class TargetKeys
{
    public const string DuplicateKey = "TARGET_KEY_DUPLICATE";

    private readonly Dictionary<string, HashSet<UInt128>> _shared = new(StringComparer.Ordinal);
    private HashSet<UInt128> _seen = [];
    private HashSet<UInt128> _sharing = [];

    /// <summary>A table starts filling.</summary>
    public void Start() => (_seen, _sharing) = ([], []);

    public void Note(TargetRow row)
    {
        if (row.Status != RowStatus.Error && !_seen.Add(Hash(row.Key)))
        {
            _sharing.Add(Hash(row.Key));
        }
    }

    /// <summary>The table is filled; true when rows of it share a key.</summary>
    public bool Finish(string table)
    {
        var shared = _sharing.Count > 0;
        if (shared)
        {
            _shared[table] = _sharing;
        }

        Start();
        return shared;
    }

    public bool IsShared(TargetRow row) =>
        row.Status != RowStatus.Error && _shared.TryGetValue(row.Table, out var keys) && keys.Contains(Hash(row.Key));

    /// <summary>A row sharing its table's key with another: an error of its own.</summary>
    public static TargetRow Duplicate(TargetRow row) => row with
    {
        Status = RowStatus.Error,
        Issues = [.. row.Issues, new SimulationIssue(DuplicateKey, IssueSeverity.Error,
            $"{row.Table} key '{row.Key}' is shared with another row of {row.Table}, so a load could not tell them apart.", Cell: row.SourceRow)],
    };

    /// <summary>A key's SHA-256, cut to 128 bits: two keys sharing one is beyond any extract's size.</summary>
    private static UInt128 Hash(string key)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        return new UInt128(BitConverter.ToUInt64(hash[..8]), BitConverter.ToUInt64(hash[8..16]));
    }
}
