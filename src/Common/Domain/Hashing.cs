using System.Security.Cryptography;
using System.Text;

namespace MeOwVERsE.Common.Domain;

public static class Hashing
{
    public static string Sha256(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Sha256(Encoding.UTF8.GetBytes(value));
    }

    public static string Sha256(ReadOnlySpan<byte> value) =>
        Convert.ToHexStringLower(SHA256.HashData(value));
}
