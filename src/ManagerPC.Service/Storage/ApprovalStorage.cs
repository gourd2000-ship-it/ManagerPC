using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ManagerPC.Service.Storage;

[SupportedOSPlatform("windows")]
public static class ApprovalStorage
{
    public static Database Open(string path, SecurityIdentifier service)
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var directory = new DirectoryInfo(path);
        if (!directory.Exists)
        {
            var security = new DirectorySecurity();
            security.SetAccessRuleProtection(true, false);
            security.SetOwner(service);
            foreach (var sid in new[] { service, admins })
                security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None, AccessControlType.Allow));
            directory.Create(security);
        }

        bool Trusted(IdentityReference? sid) => service.Equals(sid) || admins.Equals(sid);
        void Check(FileSystemInfo item, FileSystemSecurity acl)
        {
            if ((item.Attributes & FileAttributes.ReparsePoint) != 0 ||
                !Trusted(acl.GetOwner(typeof(SecurityIdentifier))) ||
                acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                    .Any(rule => rule.AccessControlType == AccessControlType.Allow && !Trusted(rule.IdentityReference)))
                throw new UnauthorizedAccessException("Untrusted approval storage.");
        }

        directory.Refresh();
        var acl = directory.GetAccessControl();
        if (!acl.AreAccessRulesProtected) throw new UnauthorizedAccessException("Unprotected approval directory.");
        Check(directory, acl);
        foreach (var file in directory.EnumerateFiles()) Check(file, file.GetAccessControl());
        var db = new Database(Path.Combine(path, "manager.db"));
        db.Initialize();
        return db;
    }
}
