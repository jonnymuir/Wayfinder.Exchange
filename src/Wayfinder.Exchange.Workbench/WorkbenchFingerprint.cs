using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Wayfinder.Exchange.Workbench;

/// <summary>
/// A short text that changes whenever anything a view shows changes on disk: the text of each file the onboarding
/// reads, each extract file's name, size and time written (an extract can be large, so it is not read), and the
/// approved run. The page asks for it every few seconds and shows the files again when it moves, so a change made
/// by an editor, an agent or git shows up without Run again.
/// </summary>
internal static class WorkbenchFingerprint
{
    public static string Of(IEnumerable<OnboardingFile> files, string extractFolder, string approvedRun)
    {
        var text = new StringBuilder();
        foreach (var file in files)
        {
            text.Append(file.Path).Append('\n').Append(File.Exists(file.Location.FullName) ? file.Text : "(none)").Append('\0');
        }

        if (Directory.Exists(extractFolder))
        {
            foreach (var file in new DirectoryInfo(extractFolder).EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.FullName, StringComparer.Ordinal))
            {
                text.Append(CultureInfo.InvariantCulture, $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}\0");
            }
        }

        text.Append(File.Exists(approvedRun) ? File.ReadAllText(approvedRun) : "(not approved)");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }
}
