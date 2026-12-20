using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace ManagerPC.Service.Auth;

internal static class SecretStore
{
    // OWASP Argon2id profile. Version the stored format before changing the cost.
    public static byte[] Derive(string password, byte[] salt)
    {
        var bytes = Encoding.UTF8.GetBytes(password);
        try
        {
            using var hash = new Argon2id(bytes)
            {
                Salt = salt,
                DegreeOfParallelism = 1,
                MemorySize = 19 * 1024,
                Iterations = 2
            };
            return hash.GetBytes(32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    public static bool Matches(string password, byte[] salt, byte[] expected)
    {
        var actual = Derive(password, salt);
        try { return CryptographicOperations.FixedTimeEquals(actual, expected); }
        finally { CryptographicOperations.ZeroMemory(actual); }
    }

    public static int BackoffSeconds(int failures) =>
        failures < 5 ? 0 : Math.Min(300, 5 << Math.Min(6, failures - 5));
}
