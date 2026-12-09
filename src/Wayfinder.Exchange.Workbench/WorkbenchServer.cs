using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// What the workbench opens: an onboarding, the port it listens on, the new system's connection string if it
/// checks against one, and the extract folder if the extract is not beside the onboarding.
/// </summary>
public sealed record WorkbenchSettings(string OnboardingPath, int Port, string? Connection = null, string? ExtractFolder = null);

/// <summary>Runs the workbench on this machine only, until stopped, and prints the address to open, token included.</summary>
public static class WorkbenchServer
{
    public static void Run(WorkbenchSettings settings, TextWriter stdout)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(stdout);
        var port = settings.Port;
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.MapWorkbench(new WorkbenchSession(settings.OnboardingPath, settings.Connection, TimeProvider.System, settings.ExtractFolder), token);
        stdout.WriteLine($"The workbench is at http://127.0.0.1:{port}/?token={token} (Ctrl+C to stop).");
        app.Run();
    }
}
