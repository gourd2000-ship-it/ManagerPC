using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ManagerPC.Core;

public sealed record History(DateTimeOffset At, string Kind, string? Action, int Minutes, string[] SiteIds, bool Export, string? Result);
public sealed record PolicyDiagnostic(DateTimeOffset At, string Details);

[SupportedOSPlatform("windows")]
public sealed class FamilyClient(bool parent, string suffix, SecurityIdentifier owner)
{
    public static bool Preview => Environment.GetCommandLineArgs().Contains("--preview");
    public static FamilyClient Local(bool parent)
    {
        using var user = WindowsIdentity.GetCurrent();
        return Preview ? new(parent, ".Preview." + user.User!.Value, user.User) :
            new(parent, "", new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null));
    }
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private async Task<JsonElement> Send(object message)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        var name = (parent ? "ManagerPC.Approval.Parent.v1" : "ManagerPC.Approval.Child.v1") + suffix;
        var raw = await ApprovalClient.ExchangeAsync(name, owner, JsonSerializer.Serialize(message, Web), timeout.Token);
        var data = JsonSerializer.Deserialize<JsonElement>(raw);
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("result", out var status))
        {
            var code = status.GetString();
            if (code is not ("Granted" or "Updated")) throw new InvalidOperationException(code switch
            {
                "BadPassword" => "암호가 맞지 않습니다.",
                "Throttled" => "잠시 후 다시 시도하세요.",
                "Duplicate" => "이미 처리된 요청입니다. 현재 시간을 확인하세요.",
                "Denied" => "이 계정에서는 허용되지 않거나 입력값이 올바르지 않습니다.",
                "NotConfigured" => "먼저 부모 계정에서 암호를 설정하세요.",
                "Unavailable" => "설정 파일이나 저장소를 확인하세요.",
                _ => "시간, 사이트와 중지 상태를 확인하세요."
            });
        }
        return data;
    }
    public async Task Command(object message) => await Send(message);
    public async Task<FamilyStatus> Status() => (await Send(new { action = "status" })).Deserialize<FamilyStatus>(Web)!;
    public async Task<ActivityReport> Report(int period) =>
        (await Send(new { action = "report", period })).Deserialize<ActivityReport>(Web)!;
    public async Task<History[]> Audit() => (await Send(new { action = "audit" })).Deserialize<History[]>(Web)!;
    public async Task<PolicyDiagnostic[]> Diagnostics() =>
        (await Send(new { action = "diagnostics" })).Deserialize<PolicyDiagnostic[]>(Web)!;
    public async Task<string> SiteFile() => (await Send(new { action = "sites" })).GetProperty("json").GetString()!;
}

public sealed class Warnings
{
    private long last;
    public int? Update(long seconds)
    {
        var prev = last; last = seconds;
        if (seconds <= 0 || seconds == prev) return null;
        if (seconds <= 10) return (int)seconds;
        if (prev > 60 && seconds <= 60) return 60;
        if (prev > 300 && seconds <= 300) return 300;
        return null;
    }
}
