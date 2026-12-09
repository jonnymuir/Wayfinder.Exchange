namespace Wayfinder.Exchange.Mcp;

/// <summary>What the host allows an authoring agent to see.</summary>
public sealed class ExchangeMcpOptions
{
    /// <summary>
    /// Whether a tool may return raw values when the agent asks for them. Off by default: data sent to
    /// an agent is data leaving the system, so profiles and runs show masked values
    /// (<c>AA999999A</c>) unless the host turns this on and the agent asks.
    /// </summary>
    public bool AllowRawValues { get; set; }

    /// <summary>
    /// The onboarding workspace the onboarding tools work in: the folder holding <c>workspace.yaml</c>. The tools
    /// read and write only YAML inside it, and read its extracts only to profile and run them.
    /// </summary>
    public string? WorkspaceRoot { get; set; }

    /// <summary>
    /// Where the onboarding's extract files are, when they are kept outside the workspace and its repository.
    /// When it is not set, they are in the <c>extract</c> folder beside the onboarding.
    /// </summary>
    public string? ExtractFolder { get; set; }
}
