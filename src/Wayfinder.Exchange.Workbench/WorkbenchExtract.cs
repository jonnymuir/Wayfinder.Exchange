using Wayfinder.Exchange.Blueprints;
using Wayfinder.Exchange.Onboarding;
using Wayfinder.Exchange.Profiling;
using Wayfinder.Exchange.Sources;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// The extract as it is: each file's profile with its first rows and each column's kinds, counts and samples, and how
/// its files appear to join, each join marked when the source profile already says so. Values are shown as they are:
/// the workbench runs on the operator's machine, so they leave nowhere.
/// </summary>
public sealed record ExtractView(IReadOnlyList<ExtractFileProfile> Files, IReadOnlyList<JoinView> Joins);

/// <summary>A column whose values are found in another file's key column, and whether the source profile already declares it with <c>belongsTo</c>.</summary>
public sealed record JoinView(string File, string Column, string KeyFile, string KeyColumn, int Matched, int Filled, bool Declared);

internal static class WorkbenchExtract
{
    public static (ExtractView? Extract, IReadOnlyList<BlueprintDiagnostic> Problems) Read(string onboardingPath, string? extractFolder)
    {
        try
        {
            var profile = WorkspaceYaml.Deserialize<Onboarding.SourceProfile>(Workspace.LoadFiles(onboardingPath).SourceYaml, "source profile");
            return (Of(ExtractProfiles.Of(onboardingPath, extractFolder, mask: false), profile), []);
        }
        catch (Exception ex) when (ex is WorkspaceYamlException or SourceReadException or IOException)
        {
            return (null, [new BlueprintDiagnostic(ex is SourceReadException read ? read.Code : "EXTRACT_UNREADABLE", "", ex.Message)]);
        }
    }

    public static ExtractView Of(ExtractProfile extract, Onboarding.SourceProfile profile) => new(
        extract.Files,
        [.. extract.Joins.Select(j => new JoinView(j.File, j.Column, j.KeyFile, j.KeyColumn, j.Matched, j.Filled, Declared(j, profile)))]);

    /// <summary>Declared when the file belongs to the key's file through this column, and the key's file is keyed by the key column; both named by header.</summary>
    private static bool Declared(JoinSuggestion join, Onboarding.SourceProfile profile) =>
        profile.Files.GetValueOrDefault(join.File) is { } file
        && file.BelongsTo.TryGetValue(join.KeyFile, out var column)
        && Header(file, column) == join.Column
        && profile.Files.GetValueOrDefault(join.KeyFile) is { Key: { } key } keyFile
        && Header(keyFile, key) == join.KeyColumn;

    private static string? Header(Onboarding.SourceFile file, string column) => file.Columns.GetValueOrDefault(column)?.Header;
}
