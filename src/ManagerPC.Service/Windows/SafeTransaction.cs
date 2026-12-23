using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Security.Extensions;
using Microsoft.Win32.SafeHandles;

namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
internal sealed class SafeTransaction
{
    private static readonly string[] Locations =
        new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(Environment.GetFolderPath).Where(Path.IsPathFullyQualified)
            .SelectMany(root => new[]
            {
                Path.Combine(root, @"AhnLab\Safe Transaction\StSess.exe"),
                Path.Combine(root, @"AhnLab\Safe Transaction\Nz32\StSess32.exe")
            }).ToArray();

    // Both helpers can run together. Keep at most one verified process per installation path.
    private readonly Dictionary<string, (int Id, long Created)> verified = new(StringComparer.OrdinalIgnoreCase);

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
        out long exited, out long kernel, out long user);

    internal static bool IsInstallPath(string image) => Locations.Contains(image, StringComparer.OrdinalIgnoreCase);

    internal bool IsVerified(string image, int id, SafeProcessHandle handle)
    {
        if (!IsInstallPath(image)) return false;
        bool hasTime = GetProcessTimes(handle, out var created, out _, out _, out _);
        if (hasTime && verified.TryGetValue(image, out var previous) && previous == (id, created)) return true;
        using var stream = File.OpenRead(image);
        var signature = FileSignatureInfo.GetFromFileStream(stream);
        using var signer = signature.SigningCertificate;
        using var timestamp = signature.TimestampCertificate;
        if (!TrustedSigner(signature.State, signature.Kind, signer?.GetNameInfo(X509NameType.SimpleName, false)))
            return false;
        if (hasTime) verified[image] = (id, created);
        return true;
    }

    internal static bool TrustedSigner(SignatureState state, SignatureKind kind, string? name) =>
        state == SignatureState.SignedAndTrusted && kind == SignatureKind.Embedded && name == "AhnLab, Inc.";
}
