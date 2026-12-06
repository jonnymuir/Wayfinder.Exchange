using System.Security.Cryptography;
using System.Text;

namespace Wayfinder.Exchange.Onboarding;

/// <summary>GUIDs the onboarding allocates: derived from the onboarding, the table and the row's key, so the same row gets the same id on every run.</summary>
internal static class AllocatedIds
{
    public static Guid For(string onboarding, string table, string key)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{onboarding}\n{table}\n{key}"))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
