using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManagerPC.Core;
using ManagerPC.Service.Auth;
using Microsoft.Win32.SafeHandles;

namespace ManagerPC.Service.Ipc;

[SupportedOSPlatform("windows")]
public sealed class ApprovalPipe(string name, SecurityIdentifier expected, bool parent,
    GrantHandler handler, Func<uint> activeSession, FamilySession? family = null)
{
    public const string ParentName = "ManagerPC.Approval.Parent.v1";
    public const string ChildName = "ManagerPC.Approval.Child.v1";
    private const string Denied = """{"result":"Denied"}""";
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class Command
    {
        public bool? Enabled { get; init; }
        public string? Json { get; init; }
        public string? Site { get; init; }
        public DayPlan[]? Days { get; init; }
        public DateOnly? RestartBaseOn { get; init; }
        public required string Action { get; init; }
        public string? Password { get; init; }
        public GrantRequest? Request { get; init; }
        public int? Period { get; init; }
        public FocusSample? Sample { get; init; }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint sessionId);

    private NamedPipeServerStream Create()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var owner = identity.User!;
        var acl = new PipeSecurity();
        acl.SetOwner(owner);
        acl.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new(owner, PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new(expected, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 4096, 4096, acl);
    }

    private bool IsAuthorized(NamedPipeServerStream pipe)
    {
        var active = activeSession();
        if (active == uint.MaxValue || !GetNamedPipeClientSessionId(pipe.SafePipeHandle, out var id) ||
            id != active) return false;
        SecurityIdentifier? caller = null;
        pipe.RunAsClient(() =>
        {
            using var identity = WindowsIdentity.GetCurrent(true);
            caller = identity?.User;
        });
        return caller == expected;
    }

    private string Dispatch(string json)
    {
        var command = JsonSerializer.Deserialize<Command>(json, Json);
        if (family != null && parent && command is { Password: null, Request: null })
        {
            switch (command)
            {
                case { Action: "schedule", Days: { } days }: family.Schedule(days, command.RestartBaseOn); break;
                case { Action: "reporting", Enabled: bool enabled }: family.SetReporting(enabled); break;
                case { Action: "clearActivity" }: family.ClearActivity(); break;
                case { Action: "report", Period: int period }: return JsonSerializer.Serialize(family.Report(period), Json);
                case { Action: "diagnostics" }: return JsonSerializer.Serialize(family.Diagnostics(), Json);
                case { Action: "stop", Enabled: bool stop }: family.Stop(stop); break;
                case { Action: "timeLimit", Enabled: bool limit }: family.SetTimeLimit(limit); break;
                case { Action: "homeworkLimit", Enabled: bool homeworkLimit }: family.SetHomeworkLimit(homeworkLimit); break;
                case { Action: "confirmClock" }: family.ConfirmClock(); break;
                case { Action: "import", Json: string data }: family.Import(data); break;
                case { Action: "toggle", Site: string id, Enabled: bool enabled }: family.Toggle(id, enabled); break;
                case { Action: "exportCapability", Site: string id, Enabled: bool enabled }: family.SetExportCapability(id, enabled); break;
                case { Action: "sites" }: return JsonSerializer.Serialize(new { json = family.SiteJson() });
                case { Action: "status" or "audit" }: break;
                default: return Denied;
            }
            if (command.Action is not ("status" or "audit")) return """{"result":"Updated"}""";
        }
        switch (command)
        {
            case { Action: "focus", Sample: { } sample } when !parent && family != null:
                family.Focus(sample);
                return """{"result":"Updated"}""";
            case { Action: "status", Password: null, Request: null }:
                if (family != null) return JsonSerializer.Serialize(family.Snapshot(), Json);
                return JsonSerializer.Serialize(handler.Status(), Json);
            case { Action: "audit", Password: null, Request: null } when parent:
                return JsonSerializer.Serialize(handler.Audit(), Json);
            case { Action: "register", Password: string initial, Request: null } when parent && family != null:
                return family.RegisterParent(initial) ? """{"result":"Updated"}""" : Denied;
            case { Action: "password", Password: string secret, Request: null } when parent:
                if (family != null) family.Password(secret); else handler.SetPassword(secret);
                return """{"result":"Updated"}""";
            case { Action: "grant", Request: { } request } when !parent &&
                (command.Password != null || request.AllowsNoPassword):
                var password = command.Password ?? "";
                return JsonSerializer.Serialize(new { result = family?.Grant(request, password) ?? handler.Submit(request, password) }, Json);
            default:
                return Denied;
        }
    }

    public async Task RunAsync(CancellationToken stop)
    {
        using var pipe = Create();
        while (!stop.IsCancellationRequested)
        {
            var connected = false;
            try
            {
                await pipe.WaitForConnectionAsync(stop);
                connected = true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var token = timeout.Token;
                var payload = await ApprovalClient.ReadAsync(pipe, parent ? 1024 * 1024 : 32768, token);
                string response;
                try { response = IsAuthorized(pipe) ? Dispatch(payload) : Denied; }
                catch (Exception ex) when (ex is JsonException or ArgumentException or UnauthorizedAccessException)
                { response = Denied; }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidDataException)
                { response = """{"result":"Unavailable"}"""; }
                await ApprovalClient.WriteAsync(pipe, response, token);
                // Keep the instance connected until the client consumes the reply.
                _ = await pipe.ReadAsync(new byte[1], token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or InvalidDataException) { }
            finally { if (connected) pipe.Disconnect(); }
        }
    }
}
