using System.Text.Json.Serialization;

namespace ManagerPC.Core;

public enum GrantKind { General, Homework, ChangeSites, Extend, Shorten, Cancel }
public enum GrantResult { Granted, BadPassword, Throttled, Duplicate, Invalid, NotConfigured }

public sealed record GrantRequest([property: JsonPropertyName("requestId")] Guid Id,
    GrantKind Kind, int Minutes, string[] SiteIds, bool Export)
{
    [JsonIgnore]
    public bool AllowsNoPassword => !Export && CanChildManage(Kind);

    public static bool CanChildManage(GrantKind kind, FamilyStatus? state = null) => kind switch
    {
        // With only the general timer enforced, extra homework would allow unrestricted use.
        GrantKind.Homework or GrantKind.Extend => state is not { Enforcing: true, HomeworkLimit: false },
        GrantKind.Shorten or GrantKind.Cancel => true,
        _ => false
    };
}
public sealed record HomeworkGrant(DateTimeOffset Deadline, string[] SiteIds, bool Export, DateTimeOffset? PausedAt = null);
public sealed record GrantStatus(bool Configured, long ExtraSeconds, HomeworkGrant? Homework, DateTimeOffset? RetryAt);
