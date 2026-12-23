using System.Security.Cryptography;

namespace Scheduler.Core;

public static class PasswordHasher
{
    private const int SaltSize = 16, KeySize = 32, Iterations = 100_000;

    public static string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
        return $"{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }

    public static bool Verify(string password, string stored)
    {
        var p = stored.Split('.');
        if (p.Length != 3) return false;
        int it = int.Parse(p[0]);
        byte[] salt = Convert.FromBase64String(p[1]);
        byte[] expected = Convert.FromBase64String(p[2]);
        byte[] actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, it, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}