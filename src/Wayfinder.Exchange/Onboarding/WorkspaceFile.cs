using YamlDotNet.RepresentationModel;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>
/// The files of a workspace an onboarding reads, by role, and the line a problem's path points at in one of
/// them, so an editor showing the file can mark it.
/// </summary>
public static class WorkspaceFile
{
    public const string Workspace = "workspace";
    public const string Source = "source";
    public const string Mapping = "mapping";
    public const string Onboarding = "onboarding";

    /// <summary>The roles of <see cref="OnboardingInputs.Paths"/>, in its order.</summary>
    public static readonly IReadOnlyList<string> Roles = [Workspace, Onboarding, Mapping, Source];

    /// <summary>
    /// The line (from 1) of the deepest part of a problem's path found in the text, such as <c>targets.people.columns.first_name</c>
    /// or <c>overrides[0].column</c>; null when the text is not YAML or holds none of the path.
    /// </summary>
    public static int? LineOf(string yaml, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        YamlNode node;
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            node = stream.Documents[0].RootNode;
        }
        catch (Exception ex) when (ex is YamlDotNet.Core.YamlException or ArgumentOutOfRangeException)
        {
            return null;
        }

        int? line = null;
        foreach (var part in path.Replace("[", ".[", StringComparison.Ordinal).Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var (next, at) = Child(node, part);
            if (next is null)
            {
                break;
            }

            (node, line) = (next, (int)at);
        }

        return line;
    }

    /// <summary>A part of a path in a node: a key of a mapping, or <c>[i]</c> of a sequence, with the line it starts on.</summary>
    private static (YamlNode? Node, long Line) Child(YamlNode node, string part) => node switch
    {
        YamlMappingNode map when map.Children.FirstOrDefault(c => c.Key is YamlScalarNode key && key.Value == part) is { Key: not null } entry
            => (entry.Value, entry.Key.Start.Line),
        YamlSequenceNode list when part.StartsWith('[') && int.TryParse(part.AsSpan(1, part.Length - 2), out var i) && i >= 0 && i < list.Children.Count
            => (list.Children[i], list.Children[i].Start.Line),
        _ => (null, 0),
    };
}
