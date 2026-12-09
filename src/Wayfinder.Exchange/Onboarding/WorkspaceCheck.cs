using System.Text.RegularExpressions;
using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Runtime;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// Checks a workspace without its extract, so it can run on every pull request: the workspace pins this version
/// of Exchange, every onboarding (<c>onboarding.yaml</c>) fits with the mapping and source profile it uses, every
/// source profile (<c>source.yaml</c>) compiles, no data file is kept in the workspace unless it says its data is
/// synthetic, and no source profile or mapping holds a value shaped like a real National Insurance number. Those
/// two are reused across customers, so they must hold no one's data; an onboarding may, and its repository is
/// classified like the extract.
/// </summary>
public static partial class WorkspaceCheck
{
    public const string OnboardingFile = "onboarding.yaml";
    public const string SourceProfileFile = "source.yaml";

    private static readonly string[] DataExtensions = [".csv", ".tsv", ".txt", ".xlsx", ".xls", ".bak", ".mdf", ".ldf", ".dat"];

    /// <param name="root">The workspace's folder.</param>
    /// <param name="files">The files to check, relative to <paramref name="root"/>: those a repository holds, ignored files aside.</param>
    public static WorkspaceCheckResult Check(string root, IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(files);
        var folder = new DirectoryInfo(root);
        var workspace = Read(folder, out var pinned);
        if (pinned is not null)
        {
            return new WorkspaceCheckResult(0, 0, [pinned]);
        }

        var all = files.Select(f => f.Replace('\\', '/')).Order(StringComparer.Ordinal).Select(f => new Entry(f, folder)).ToList();
        var onboardings = all.Where(f => f.IsOnboarding).ToList();
        var profiles = all.Where(f => f.IsSourceProfile).ToList();
        var problems = new List<WorkspaceProblem>();
        if (workspace.Data != WorkspaceDefinition.SyntheticData)
        {
            problems.AddRange(all.Where(f => f.IsData).Select(f => new WorkspaceProblem(f.Name, "DATA_FILE_IN_WORKSPACE", "A data file is kept in the workspace. Keep the extract outside it, and run with --extract.")));
        }

        problems.AddRange(onboardings.SelectMany(Onboarding));
        problems.AddRange(profiles.SelectMany(SourceProfile));
        problems.AddRange(all.Where(f => f.IsShared).SelectMany(NationalInsuranceNumbers));
        return new WorkspaceCheckResult(onboardings.Count, profiles.Count, problems);
    }

    private static WorkspaceDefinition Read(DirectoryInfo root, out WorkspaceProblem? problem)
    {
        try
        {
            Workspace.Check(root.FullName);
            problem = null;
            return WorkspaceYaml.Deserialize<WorkspaceDefinition>(File.ReadAllText(Path.Combine(root.FullName, Workspace.MarkerFile)), "workspace");
        }
        catch (Exception ex) when (ex is SourceReadException or WorkspaceYamlException)
        {
            problem = new WorkspaceProblem(Workspace.MarkerFile, ex is SourceReadException read ? read.Code : "WORKSPACE_YAML_INVALID", ex.Message);
            return new WorkspaceDefinition();
        }
    }

    /// <summary>A file of the workspace: its name relative to the workspace, and the workspace's folder.</summary>
    private sealed record Entry(string Name, DirectoryInfo Root)
    {
        private string FileName => Path.GetFileName(Name);

        public string FullPath => Path.Combine(Root.FullName, Name);

        public bool IsOnboarding => FileName == OnboardingFile;

        public bool IsSourceProfile => FileName == SourceProfileFile;

        public bool IsData => DataExtensions.Contains(Path.GetExtension(Name).ToLowerInvariant()) || FileName == "result.json";

        /// <summary>A YAML file reused across customers: anything but an onboarding and the workspace's marker.</summary>
        public bool IsShared => Name.EndsWith(".yaml", StringComparison.Ordinal) && !IsOnboarding && FileName != Workspace.MarkerFile;
    }

    private static IEnumerable<WorkspaceProblem> Onboarding(Entry file) =>
        Problems(file, () => OnboardingRunner.Check(Workspace.LoadFiles(file.FullPath)));

    private static IEnumerable<WorkspaceProblem> SourceProfile(Entry file) =>
        Problems(file, () => MappingBlueprintValidator.Validate(SourceCompiler.Compile(
            WorkspaceYaml.Deserialize<SourceProfile>(File.ReadAllText(file.FullPath), "source profile"))));

    /// <summary>A file's problems, with one that stops it being read at all reported as a problem too.</summary>
    private static IEnumerable<WorkspaceProblem> Problems(Entry file, Func<IReadOnlyList<BlueprintDiagnostic>> check)
    {
        IReadOnlyList<BlueprintDiagnostic> found;
        try
        {
            found = check();
        }
        catch (Exception ex) when (ex is SourceReadException or WorkspaceYamlException or IOException)
        {
            found = [new BlueprintDiagnostic(ex is SourceReadException read ? read.Code : "FILE_UNREADABLE", "", ex.Message)];
        }

        return found.Select(d => new WorkspaceProblem(file.Name, d.Code, d.Path.Length == 0 ? d.Message : $"{d.Path}: {d.Message}"));
    }

    private static IEnumerable<WorkspaceProblem> NationalInsuranceNumbers(Entry file) =>
        NationalInsuranceNumber().Matches(File.ReadAllText(file.FullPath))
            .Select(_ => new WorkspaceProblem(file.Name, "PERSONAL_DATA_IN_SHARED_FILE", "A value is shaped like a real National Insurance number. Source profiles and mappings are reused across customers and hold no one's data; synthetic ones use the QQ prefix."))
            .Take(1);

    /// <summary>
    /// The shape of an issued National Insurance number: two prefix letters, six digits, a suffix A to D. The first
    /// letter is never D, F, I, Q, U or V, so the QQ numbers fixtures use never match.
    /// </summary>
    [GeneratedRegex(@"\b[A-CEGHJ-PR-TW-Z][A-CEGHJ-NPR-TW-Z] ?\d{2} ?\d{2} ?\d{2} ?[A-D]\b", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NationalInsuranceNumber();
}
