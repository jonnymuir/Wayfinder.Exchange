using System.Security.Cryptography;
using System.Text;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>A sample of an extract: the onboarding with its extract cut down, and how many members it holds of how many.</summary>
public sealed record SampledExtract(OnboardingInputs Inputs, int Members, int Of)
{
    /// <summary>
    /// A run record of the sample as it should be read: control totals and reconciliations count the whole
    /// extract, so they are left out; it passes when the sample ran, fits, and its worked examples hold.
    /// </summary>
    public static RunRecord Record(RunRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var checks = record.Checks with { Controls = [], Reconciliations = [] };
        return record with { Checks = checks, Passed = record.Status == BatchStatus.Completed && record.Problems.Count == 0 && checks.AllPassed };
    }
}

/// <summary>
/// Samples of large extracts, each kept while its extract, source profile and onboarding are unchanged, so the
/// workbench and the MCP tools take a sample once rather than at every run. An edit to the mapping keeps it.
/// </summary>
public sealed class ExtractSampleCache
{
    private const int Kept = 8;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, SampledExtract> _samples = new(StringComparer.Ordinal);

    /// <summary>The inputs to run: a large extract's sample, or the inputs as they are; and the sample, if there is one.</summary>
    public (OnboardingInputs Run, SampledExtract? Sample) For(OnboardingInputs inputs)
    {
        if (!ExtractSample.IsLarge(inputs))
        {
            return (inputs, null);
        }

        var key = $"{Extract.Hash(inputs.Files)}\n{MappingBlueprintYaml.Hash(inputs.SourceYaml)}\n{MappingBlueprintYaml.Hash(inputs.OnboardingYaml)}";
        lock (_gate)
        {
            if (!_samples.TryGetValue(key, out var sample))
            {
                if (_samples.Count >= Kept)
                {
                    _samples.Clear();
                }

                sample = _samples[key] = ExtractSample.Of(inputs);
            }

            return (inputs with { Files = sample.Inputs.Files }, sample);
        }
    }
}

/// <summary>
/// Cuts a large extract down to a sample that runs in a moment, for the workbench and the MCP tools: the first
/// members, every member an override or a worked example names, and every row that belongs to them, however
/// deep. A file nothing belongs to is kept whole when it is small, as a lookup file such as a list of schemes
/// is, and otherwise cut to its first rows. Members are the rows of a file other files belong to. The sample is
/// taken in two passes over the files, without holding them: one to find which member each row belongs to,
/// one to keep the rows of the members sampled.
/// </summary>
public static class ExtractSample
{
    /// <summary>An extract over this size runs as a sample in the workbench and the MCP tools.</summary>
    public const long LargeBytes = 20L << 20;

    /// <summary>How many members a sample starts from.</summary>
    public const int Members = 1000;

    /// <summary>A file nothing belongs to with up to this many rows is kept whole.</summary>
    public const int WholeFileRows = 100_000;

    /// <summary>Whether an extract is large enough to run as a sample.</summary>
    public static bool IsLarge(OnboardingInputs inputs) => (inputs ?? throw new ArgumentNullException(nameof(inputs))).Files.Sum(file => file.Length ?? 0) > LargeBytes;

    public static SampledExtract Of(OnboardingInputs inputs, int members = Members)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var profile = WorkspaceYaml.Deserialize<SourceProfile>(inputs.SourceYaml, "source profile");
        var onboarding = WorkspaceYaml.Deserialize<OnboardingDefinition>(inputs.OnboardingYaml, "onboarding");
        var blueprint = SourceCompiler.Compile(profile);
        var sheets = new ExtractSheets(inputs.Files);
        var layouts = blueprint.RecordSets.ToDictionary(set => set.Key, set => RecordSetLayout.Build(set, sheets, []), StringComparer.Ordinal);
        var named = onboarding.Overrides.Select(o => (o.File, o.Key.Trim()))
            .Concat(onboarding.Examples.SelectMany(e => e.Source.Select(s => (s.Key, s.Value.Trim())))).ToHashSet();
        var roots = new Roots(blueprint, layouts, named, members);
        roots.Find();
        var files = inputs.Files.Select(file => layouts.GetValueOrDefault(file.Name) is { } layout
            ? Sampled(file, roots.Keep(blueprint.RecordSets.Single(s => s.Key == file.Name), layout), members)
            : file).ToList();
        return new SampledExtract(inputs with { Files = files }, roots.Sampled, roots.Members);
    }

    private static ExtractFile Sampled(ExtractFile file, IEnumerable<RawRow> kept, int members)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"sample of {file.Hash} from {members} members")));
        return new ExtractFile(file.Name, new RawBatchSnapshot(hash, [new RawSheet(null, [.. kept])]));
    }

    /// <summary>Which member each row belongs to, and which members are sampled. A member is named by its file and key.</summary>
    private sealed class Roots(MappingBlueprint blueprint, Dictionary<string, RecordSetLayout?> layouts, HashSet<(string, string)> named, int members)
    {
        private readonly HashSet<string> _parents = blueprint.RecordSets.Select(s => s.Parent?.RecordSet).OfType<string>().ToHashSet(StringComparer.Ordinal);
        private readonly Dictionary<string, Dictionary<string, string>> _rootOf = new(StringComparer.Ordinal);
        private readonly HashSet<string> _sampled = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _sizes = new(StringComparer.Ordinal);

        /// <summary>How many members the extract has: the rows of the files others belong to, or of every file when none do.</summary>
        public int Members => blueprint.RecordSets.Where(IsMemberFile).Sum(set => _sizes.GetValueOrDefault(set.Key));

        /// <summary>How many members the sample holds.</summary>
        public int Sampled => _sampled.Count(root => IsMemberFile(blueprint.RecordSets.Single(s => s.Key == root[..root.IndexOf('\n', StringComparison.Ordinal)])));

        /// <summary>The first pass: each record set in order, parents before their children.</summary>
        public void Find()
        {
            foreach (var set in blueprint.RecordSets.Where(set => layouts[set.Key] is not null))
            {
                var layout = layouts[set.Key]!;
                var index = _parents.Contains(set.Key) ? _rootOf[set.Key] = new Dictionary<string, string>(StringComparer.Ordinal) : null;
                foreach (var row in layout.DataRows())
                {
                    Visit(set, layout, row, index);
                }
            }
        }

        /// <summary>Notes the member a row belongs to: counted if it is a root, indexed if others belong to its file, sampled if it is named.</summary>
        private void Visit(RecordSetDefinition set, RecordSetLayout layout, RawRow row, Dictionary<string, string>? index)
        {
            if (RootOf(set, layout, row) is not { } root)
            {
                return;
            }

            Count(set, root);
            if (Key(set, layout, row) is not { } key)
            {
                return;
            }

            index?.TryAdd(key, root);
            if (named.Contains((set.Key, key)))
            {
                _sampled.Add(root);
            }
        }

        /// <summary>The second pass over one file: the rows up to its header, and its rows that belong to a sampled member.</summary>
        public IEnumerable<RawRow> Keep(RecordSetDefinition set, RecordSetLayout layout) =>
            layout.Header().Concat(layout.DataRows().Where(row => KeptWhole(set) || (RootOf(set, layout, row) is { } root && _sampled.Contains(root))));

        private bool IsMemberFile(RecordSetDefinition set) => set.Parent is null && (_parents.Contains(set.Key) || _parents.Count == 0);

        /// <summary>A small file nothing belongs to, such as a list of schemes, is kept whole.</summary>
        private bool KeptWhole(RecordSetDefinition set) =>
            set.Parent is null && !_parents.Contains(set.Key) && _parents.Count > 0 && _sizes.GetValueOrDefault(set.Key) <= WholeFileRows;

        /// <summary>A root row is sampled when it is among its file's first rows.</summary>
        private void Count(RecordSetDefinition set, string root)
        {
            if (set.Parent is not null)
            {
                return;
            }

            _sizes[set.Key] = _sizes.GetValueOrDefault(set.Key) + 1;
            if (_sizes[set.Key] <= members)
            {
                _sampled.Add(root);
            }
        }

        /// <summary>The member a row belongs to: a root row is its own, a child row its parent's; null when its parent cannot be found.</summary>
        private string? RootOf(RecordSetDefinition set, RecordSetLayout layout, RawRow row)
        {
            if (set.Parent is null)
            {
                return $"{set.Key}\n{Key(set, layout, row) ?? $"R{row.RowNumber}"}";
            }

            var link = layout.CellFor(row, set.Parent.On)?.Value.Trim();
            return link is null ? null : _rootOf.GetValueOrDefault(set.Parent.RecordSet)?.GetValueOrDefault(link);
        }

        private static string? Key(RecordSetDefinition set, RecordSetLayout layout, RawRow row) =>
            set.RowKey is null ? null : layout.CellFor(row, set.RowKey)?.Value.Trim() is { Length: > 0 } key ? key : null;
    }
}
