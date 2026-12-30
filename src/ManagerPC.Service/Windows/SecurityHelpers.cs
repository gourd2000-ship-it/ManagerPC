using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Security.Extensions;
using Microsoft.Win32.SafeHandles;

namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
internal sealed class SecurityHelpers
{
    private const int MaxCached = 64;
    private const string AhnLab = "AhnLab, Inc.";
    private static readonly (string Prefix, string Publisher)[] VendorRoots = BuildVendorRoots();

    private static (string Prefix, string Publisher)[] BuildVendorRoots()
    {
        var roots = new List<(string Prefix, string Publisher)>();
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            if (!Path.IsPathFullyQualified(root)) continue;
            roots.Add((Path.Combine(root, "AhnLab") + Path.DirectorySeparatorChar, AhnLab));
            if (folder == Environment.SpecialFolder.ProgramFiles)
                roots.Add((Path.Combine(root, "White Security Center") + Path.DirectorySeparatorChar, "Everyzone Inc."));
        }
        return roots.ToArray();
    }

    // Track verified (path, pid, start time) tuples so concurrent instances do not re-hash every poll.
    private readonly HashSet<(string Image, int Id, long Created)> verified = [];

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
        out long exited, out long kernel, out long user);

    internal static string? ExpectedPublisher(string image)
    {
        if (!Path.IsPathFullyQualified(image)) return null;
        string full;
        try { full = Path.GetFullPath(image); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        foreach (var (prefix, publisher) in VendorRoots)
            if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return publisher;
        return null;
    }

    internal static bool IsInstallPath(string image) => ExpectedPublisher(image) != null;

    internal bool IsVerified(string image, int id, SafeProcessHandle handle)
    {
        if (ExpectedPublisher(image) == null) return false;
        var keyPath = Path.GetFullPath(image).ToLowerInvariant();
        bool hasTime = GetProcessTimes(handle, out var created, out _, out _, out _);
        if (hasTime && verified.Contains((keyPath, id, created))) return true;
        using var stream = File.OpenRead(image);
        var signature = FileSignatureInfo.GetFromFileStream(stream);
        using var signer = signature.SigningCertificate;
        using var timestamp = signature.TimestampCertificate;
        if (!TrustedSigner(image, signature.State, signature.Kind, signer?.GetNameInfo(X509NameType.SimpleName, false)))
            return false;
        if (hasTime)
        {
            if (verified.Count >= MaxCached) verified.Clear();
            verified.Add((keyPath, id, created));
        }
        return true;
    }

    internal static bool TrustedSigner(string image, SignatureState state, SignatureKind kind, string? name) =>
        state == SignatureState.SignedAndTrusted && kind == SignatureKind.Embedded &&
        ExpectedPublisher(image) is string expected && name == expected;
}
