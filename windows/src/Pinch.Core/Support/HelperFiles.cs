using System.Security.Cryptography;

namespace Pinch.Core;

/// <summary>Whether the helper shipped with the app has to be copied over the installed one (Mac <c>refreshHelper</c>).</summary>
public static class HelperFiles
{
    /// <summary>True when there is no installed copy or its SHA-256 differs from the shipped one.</summary>
    public static bool NeedsCopy(byte[] source, byte[]? target) =>
        target is null || !SHA256.HashData(source).AsSpan().SequenceEqual(SHA256.HashData(target));
}
