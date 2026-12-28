using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using ManagerPC.Service.Windows;
using ManagerPC.Service.Ipc;
using ManagerPC.Core;
using Microsoft.Security.Extensions;
using Microsoft.Win32;
namespace ManagerPC.Tests;

[SupportedOSPlatform("windows")]
public class PlatformTests
{
    [Fact]
    public void AccessDeniedShowsOnlyTheBlockedFileNameWhileTheFaultIsActive()
    {
        var error = new System.ComponentModel.Win32Exception(5);
        Assert.Null(ApprovalWorker.DeniedApp(error));
        error.Data["app"] = "C:\\private\\folder\\Example.exe\r\n";
        Assert.Equal("Example.exe", ApprovalWorker.DeniedApp(new IOException("close", error)));
        var other = new System.ComponentModel.Win32Exception(87);
        other.Data["app"] = "Example.exe";
        Assert.Null(ApprovalWorker.DeniedApp(other));
    }

    [Fact]
    public void DisplayClockExcludesStandbyWorkEvenWithoutPollingOrWithDuplicateNotifications()
    {
        long awake = 50;
        var display = new DisplayClock(() => awake);
        Assert.Equal(50, display.Ticks());
        awake += 7;
        display.Set(false);
        awake += 500;
        display.Set(false);
        Assert.False(display.On);
        Assert.Equal(57, display.Ticks());
        awake += 250;
        display.Set(true);
        display.Set(true);
        awake += 3;
        Assert.True(display.On);
        Assert.Equal(60, display.Ticks());
    }

    [Theory]
    [InlineData("STSESS.EXE")]
    [InlineData(@"Nz32\StSess32.exe")]
    public void SessionHelperIsNotAllowedByFileNameAlone(string relativePath)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var install = Path.Combine(root, @"AhnLab\Safe Transaction");
        Assert.True(SecurityHelpers.IsInstallPath(Path.Combine(install, relativePath)));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(install, "Other.exe")));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(install, "StSess32.exe")));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(install, "Nz32", "StSess.exe")));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(install, "MUpdate2", relativePath)));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(Path.GetTempPath(), @"AhnLab\Safe Transaction", relativePath)));
        foreach (var mode in new[] { OperatingMode.Waiting, OperatingMode.Homework })
        {
            Assert.True(AppDecision.Restrict(Path.GetFileName(relativePath), true, mode));
            Assert.True(AppDecision.Restrict("game.exe", true, mode));
        }
    }

    [Theory]
    [InlineData(Environment.SpecialFolder.ProgramFilesX86, @"AhnLab\EPP Agent\1.0\bin\neat.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFilesX86, @"AhnLab\ESA Agent\1.0\esaui.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFiles, @"AhnLab\V3IS90\V3UI.exe", "AhnLab, Inc.")]
    [InlineData(Environment.SpecialFolder.ProgramFiles, @"White Security Center\Agent\WSCTray.exe", "Everyzone Inc.")]
    public void EndpointHelperRequiresItsExactInstallationPathAndPublisher(
        Environment.SpecialFolder folder, string relativePath, string publisher)
    {
        var image = Path.Combine(Environment.GetFolderPath(folder), relativePath);
        var other = publisher == "AhnLab, Inc." ? "Everyzone Inc." : "AhnLab, Inc.";
        Assert.True(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndTrusted, SignatureKind.Embedded, publisher));
        Assert.False(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndTrusted, SignatureKind.Embedded, other));
        Assert.False(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndNotTrusted, SignatureKind.Embedded, publisher));
        Assert.False(SecurityHelpers.TrustedSigner(image, SignatureState.SignedAndTrusted, SignatureKind.None, publisher));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(Path.GetTempPath(), relativePath)));
        Assert.False(SecurityHelpers.IsInstallPath(Path.Combine(Path.GetDirectoryName(image)!, "other.exe")));
        foreach (var mode in new[] { OperatingMode.Waiting, OperatingMode.Homework })
            Assert.True(AppDecision.Restrict(Path.GetFileName(image), true, mode));
    }

    [Theory]
    [InlineData(SignatureState.SignedAndTrusted, SignatureKind.Embedded, "AhnLab, Inc.", true)]
    [InlineData(SignatureState.SignedAndTrusted, SignatureKind.Embedded, "Other, Inc.", false)]
    [InlineData(SignatureState.SignedAndNotTrusted, SignatureKind.Embedded, "AhnLab, Inc.", false)]
    [InlineData(SignatureState.Invalid, SignatureKind.Embedded, "AhnLab, Inc.", false)]
    [InlineData(SignatureState.Unsigned, SignatureKind.None, null, false)]
    public void OnlyTrustedAhnLabSignatureQualifies(SignatureState state, SignatureKind kind, string? publisher, bool expected)
    {
        var image = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            @"AhnLab\Safe Transaction\StSess.exe");
        Assert.Equal(expected, SecurityHelpers.TrustedSigner(image, state, kind, publisher));
    }

    [Fact]
    public void PinnedHandleDistinguishesExitedProcessesFromLiveOnes()
    {
        using var current = Process.GetCurrentProcess();
        Assert.False(WindowsEnforcement.Exited(current.SafeHandle));
        using var finished = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /c exit 0")
            { UseShellExecute = false, CreateNoWindow = true })!;
        var handle = finished.SafeHandle;
        Assert.True(finished.WaitForExit(5000));
        Assert.True(WindowsEnforcement.Exited(handle));
    }

    [Fact]
    public void WtsReadOnlySnapshotIdentifiesTestProcess()
    {
        using var me = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        var p = Assert.Single(WindowsSession.Processes(), x => x.Id == Environment.ProcessId);
        Assert.Equal(process.SessionId, p.Session);
        Assert.Equal(me.User, p.Owner);
        Assert.NotEmpty(p.Name);
        Assert.True(WindowsSession.AwakeTicks() > 0);
        using var session = new WindowsSession();
        Assert.False(session.Active(null));
    }

    [Fact]
    public void SwitchingHomeworkRemovesSchoolPopupPermissionFromRegistry()
    {
        var path = @"Software\ManagerPC-tests-" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            var writer = new ChromeStore(key);
            var sites = new Service.Sites.SiteStore(Path.Combine(AppContext.BaseDirectory, "sites.json"))
                .Read().Sites.Select(site => site with { Enabled = true }).ToArray();
            var fox = ChromePolicy.Probe(sites, "fox", false);
            writer.Write(fox.Diff(writer.Read()));
            Assert.Equal("https://school.littlefox.co.kr:443", writer.Read()["PopupsAllowedForUrls/1"]);
            Assert.Empty(fox.Diff(writer.Read()));

            var canva = ChromePolicy.Probe(sites, "canva", false);
            writer.Write(canva.Diff(writer.Read()));
            Assert.False(writer.Read().ContainsKey("PopupsAllowedForUrls/1"));
            Assert.Empty(canva.Diff(writer.Read()));
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }
    [Fact]
    public void RegistryCodecRoundTripInTemporaryCurrentUserKey()
    {
        var path = @"Software\ManagerPC-tests-" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key.SetValue("External", 9);
            var writer = new ChromeStore(key);
            var goal = ChromePolicy.Build(OperatingMode.Waiting, [], null);
            writer.Write(goal.Diff(writer.Read()));
            Assert.Empty(goal.Diff(writer.Read()));
            Assert.Equal(9, key.GetValue("External"));
            using var list = key.CreateSubKey("URLAllowlist");
            list.SetValue("3", "bad");
            writer.Write(goal.Diff(writer.Read()));
            Assert.Empty(list.GetValueNames());
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(path, false); }
    }
    [Fact]
    public void ChargingRequiresAnUnlockedChildWithDisplayOnAndLidOpen()
    {
        Assert.True(WindowsSession.Charge(true, true, true, false));
        Assert.False(WindowsSession.Charge(true, true, true, true));
        Assert.False(WindowsSession.Charge(true, true, false, false));
        Assert.False(WindowsSession.Charge(false, true, true, false));
        Assert.False(WindowsSession.Charge(true, false, true, false));
    }

    [Fact]
    public void ClosingLidPausesEvenWithExternalDisplayAndOverlappingPowerEvents()
    {
        long awake = 10;
        var display = new DisplayClock(() => awake);
        display.Set(closed: true);
        awake += 50;
        display.Set(on: true);
        Assert.False(display.On);
        Assert.Equal(10, display.Ticks());
        display.Set(on: false);
        awake += 12;
        display.Set(closed: false);
        Assert.False(display.On);
        awake += 9;
        display.Set(on: true);
        Assert.True(display.On);
        awake += 3;
        Assert.Equal(13, display.Ticks());

        display.Set(closed: true);
        awake += 100;
        display.Set(closed: true);
        display.Set(closed: false);
        Assert.Equal(13, display.Ticks());
        Assert.True(display.On);
    }
}
