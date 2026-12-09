namespace Wayfinder.Exchange.Mcp;

/// <summary>A tool's answer when it could not do what was asked: a stable code and what to do.</summary>
public sealed record ToolProblem(string Code, string Message);

/// <summary>What the host lets a tool show.</summary>
internal static class RawValues
{
    /// <summary>Whether to show raw values: only when the agent asked and the host allows it.</summary>
    public static bool Shown(bool requested, ExchangeMcpOptions options) => requested && options.AllowRawValues;
}
