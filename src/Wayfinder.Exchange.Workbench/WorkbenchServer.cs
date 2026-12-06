using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Wayfinder.Exchange.Workbench;

/// <summary>Runs the workbench on this machine only, until stopped, and prints the address to open, token included.</summary>
public static class WorkbenchServer
{
    public static void Run(string onboardingPath, int port, string? connection, TextWriter stdout)
    {
        ArgumentNullException.ThrowIfNull(stdout);
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls($"http://127.0.0.1:{port}");
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.MapWorkbench(new WorkbenchSession(onboardingPath, connection, TimeProvider.System), token);
        stdout.WriteLine($"The workbench is at http://127.0.0.1:{port}/?token={token} (Ctrl+C to stop).");
        app.Run();
    }
}
