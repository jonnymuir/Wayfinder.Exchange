namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// One of the files an onboarding reads, as the YAML view shows it: its role, its path in the workspace, its exact
/// text, the hash of that text (which a save must name, so it never overwrites a change made since), and the
/// last run's problems on their lines.
/// </summary>
public sealed record WorkbenchFile(string Role, string Path, string Text, string Hash, IReadOnlyList<LineProblem> Problems);

/// <summary>A problem on a line of a file, for the editor to mark.</summary>
public sealed record LineProblem(int Line, string Severity, string Message);

/// <summary>What a save asks for: a file by its path in the workspace, its new text, and the hash of the text it was edited from.</summary>
public sealed record FileSave(string Path, string Text, string BaseHash);
