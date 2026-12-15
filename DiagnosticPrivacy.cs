using System.Security.Cryptography;

namespace LocalToolkit;

internal static class DiagnosticPrivacy
{
    // Do not include exception messages or stack traces from files, plugin settings or requests.
    internal static string Error(Exception error) => error.GetBaseException() switch
    {
        HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code}",
        var cause => $"{cause.GetType().Name} (0x{cause.HResult:X8})",
    };
}

// Keep MOVE and POS rows comparable within this session without saving the actual game object ID.
internal sealed class TargetAliases
{
    private readonly byte[] key = RandomNumberGenerator.GetBytes(32);

    internal string For(ulong id)
    {
        if (id == 0) return "0";
        Span<byte> digest = stackalloc byte[32];
        HMACSHA256.HashData(key, BitConverter.GetBytes(id), digest);
        return "T" + Convert.ToHexString(digest[..8]);
    }
}
