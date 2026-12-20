using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text;

namespace ManagerPC.Service.Ipc;

[SupportedOSPlatform("windows")]
public static class ApprovalClient
{
    public static async Task<string> ExchangeAsync(string name, SecurityIdentifier trustedOwner,
        string json, CancellationToken token)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeAccessRights.ReadWrite,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Identification, HandleInheritability.None);
        await pipe.ConnectAsync(3000, token);
        if (!trustedOwner.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
            throw new UnauthorizedAccessException("Untrusted pipe owner.");
        await WriteAsync(pipe, json, token);
        return await ReadAsync(pipe, 2 * 1024 * 1024, token);
    }

    internal static async Task<string> ReadAsync(Stream pipe, int limit, CancellationToken token)
    {
        var prefix = new byte[4];
        await pipe.ReadExactlyAsync(prefix, token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length < 1 || length > limit) throw new InvalidDataException("Invalid message size.");
        var bytes = new byte[length];
        await pipe.ReadExactlyAsync(bytes, token);
        return Encoding.UTF8.GetString(bytes);
    }

    internal static async Task WriteAsync(Stream pipe, string message, CancellationToken token)
    {
        var body = Encoding.UTF8.GetBytes(message);
        var prefix = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, body.Length);
        await pipe.WriteAsync(prefix, token);
        await pipe.WriteAsync(body, token);
    }
}
