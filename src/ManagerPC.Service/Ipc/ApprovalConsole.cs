using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using ManagerPC.Core;

namespace ManagerPC.Service.Ipc;

[SupportedOSPlatform("windows")]
public static class ApprovalConsole
{
    public sealed record Command(bool Parent, string Action, GrantRequest? Request = null)
    {
        public bool NeedsPassword => Action == "password" || Action == "grant" && Request?.AllowsNoPassword != true;
    }

    public static Command Parse(string[] args)
    {
        static int Minutes(string value) =>
            int.TryParse(value, out var n) && n > 0 ? n : throw new ArgumentException();
        static Command Grant(GrantKind kind, int minutes, string? sites = null, bool export = false) =>
            new(false, "grant", new(Guid.NewGuid(), kind, minutes, sites?.Split(',') ?? [], export));

        var export = args is [.., "--export"];
        if (export && args[0] is not ("homework" or "sites")) throw new ArgumentException();
        return (export ? args[..^1] : args) switch
        {
            ["password"] => new(true, "password"),
            ["audit"] => new(true, "audit"),
            ["diagnostics"] => new(true, "diagnostics"),
            ["parent-status"] => new(true, "status"),
            ["status"] => new(false, "status"),
            ["general", var minutes] => Grant(GrantKind.General, Minutes(minutes)),
            ["homework", var minutes, var sites] => Grant(GrantKind.Homework, Minutes(minutes), sites, export),
            ["sites", var sites] => Grant(GrantKind.ChangeSites, 0, sites, export),
            ["extend", var minutes] => Grant(GrantKind.Extend, Minutes(minutes)),
            ["shorten", var minutes] => Grant(GrantKind.Shorten, Minutes(minutes)),
            ["cancel"] => Grant(GrantKind.Cancel, 0),
            _ => throw new ArgumentException()
        };
    }

    private static string ReadSecret()
    {
        if (Console.IsInputRedirected) throw new InvalidOperationException();
        Console.Write("앱 전용 암호 입력 > ");
        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(true);
            if (key.Key == ConsoleKey.Enter) break;
            if (key.Key == ConsoleKey.Escape) throw new OperationCanceledException();
            if (key.Key == ConsoleKey.Backspace && text.Length > 0) text.Length--;
            else if (!char.IsControl(key.KeyChar)) text.Append(key.KeyChar);
            if (text.Length > 1024) throw new ArgumentException();
        }
        Console.WriteLine();
        if (text.Length == 0) throw new ArgumentException();
        return text.ToString();
    }

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var cmd = Parse(args);
            var password = cmd.NeedsPassword ? ReadSecret() : null;
            if (cmd.Action == "password")
            {
                Console.WriteLine("암호를 다시 입력하세요. 저장하면 기존 승인이 취소됩니다.");
                if (password != ReadSecret()) throw new ArgumentException();
            }
            var json = JsonSerializer.Serialize(new { cmd.Action, password, cmd.Request }, JsonSerializerOptions.Web);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var result = await ApprovalClient.ExchangeAsync(
                cmd.Parent ? ApprovalPipe.ParentName : ApprovalPipe.ChildName,
                new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), json, timeout.Token);
            Console.WriteLine(result);
            using var doc = JsonDocument.Parse(result);
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("result", out var code) &&
                code.GetString() is not ("Granted" or "Updated") ? 1 : 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine("명령과 암호 입력을 확인하세요. 암호는 콘솔에서만 입력합니다.");
            return 2;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or TimeoutException
            or OperationCanceledException or InvalidDataException or JsonException)
        {
            Console.Error.WriteLine("승인 결과를 확인할 수 없습니다. 다시 요청하기 전에 status로 확인하세요.");
            return 1;
        }
    }
}
