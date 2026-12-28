using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Security.Extensions;
using Microsoft.Win32.SafeHandles;

namespace ManagerPC.Service.Windows;

[SupportedOSPlatform("windows")]
internal sealed class SecurityHelpers
{
    private const string AhnLab = "AhnLab, Inc.";
    private static readonly Dictionary<string, string> Publishers = Installations();

    private static Dictionary<string, string> Installations()
    {
        var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var root = Environment.GetFolderPath(folder);
            if (!Path.IsPathFullyQualified(root)) continue;
            paths[Path.Combine(root, @"AhnLab\Safe Transaction\StSess.exe")] = AhnLab;
            paths[Path.Combine(root, @"AhnLab\Safe Transaction\Nz32\StSess32.exe")] = AhnLab;
            if (folder == Environment.SpecialFolder.ProgramFilesX86)
            {
                paths[Path.Combine(root, @"AhnLab\EPP Agent\1.0\bin\neat.exe")] = AhnLab;
                paths[Path.Combine(root, @"AhnLab\ESA Agent\1.0\esaui.exe")] = AhnLab;
            }
            else
            {
                paths[Path.Combine(root, @"AhnLab\V3IS90\V3UI.exe")] = AhnLab;
                paths[Path.Combine(root, @"White Security Center\Agent\WSCTray.exe")] = "Everyzone Inc.";
            }
        }
        return paths;
    }

    // Keep at most one verified process per installation path.
    private readonly Dictionary<string, (int Id, long Created)> verified = new(StringComparer.OrdinalIgnoreCase);

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long created,
        out long exited, out long kernel, out long user);

    internal static bool IsInstallPath(string image) => Publishers.ContainsKey(image);

    internal bool IsVerified(string image, int id, SafeProcessHandle handle)
    {
        if (!IsInstallPath(image)) return false;
        bool hasTime = GetProcessTimes(handle, out var created, out _, out _, out _);
        if (hasTime && verified.TryGetValue(image, out var previous) && previous == (id, created)) return true;
        using var stream = File.OpenRead(image);
        var signature = FileSignatureInfo.GetFromFileStream(stream);
        using var signer = signature.SigningCertificate;
        using var timestamp = signature.TimestampCertificate;
        if (!TrustedSigner(image, signature.State, signature.Kind, signer?.GetNameInfo(X509NameType.SimpleName, false)))
            return false;
        if (hasTime) verified[image] = (id, created);
        return true;
    }

    internal static bool TrustedSigner(string image, SignatureState state, SignatureKind kind, string? name) =>
        state == SignatureState.SignedAndTrusted && kind == SignatureKind.Embedded &&
        Publishers.TryGetValue(image, out var expected) && name == expected;
}
