using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using PerpArena.Application.Abstractions;

namespace PerpArena.Infrastructure.Security;

public sealed class Argon2PasswordHasher : IPasswordHasher
{
    private const int MemorySizeKb = 19456; // 19 MiB (OWASP recommended baseline)
    private const int Iterations = 2;
    private const int DegreeOfParallelism = 1;
    private const int SaltSizeBytes = 16;
    private const int HashSizeBytes = 32;
    private const int Version = 19;

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);

        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        var hash = ComputeHash(password, salt, MemorySizeKb, Iterations, DegreeOfParallelism, HashSizeBytes);

        return $"$argon2id$v={Version}$m={MemorySizeKb},t={Iterations},p={DegreeOfParallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool Verify(string password, string encodedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(encodedHash))
        {
            return false;
        }

        // Expected format: $argon2id$v=19$m=<kb>,t=<iter>,p=<par>$<salt_b64>$<hash_b64>
        var parts = encodedHash.Split('$', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5 || !string.Equals(parts[0], "argon2id", StringComparison.Ordinal))
        {
            return false;
        }

        if (!TryParseParameters(parts[2], out var memoryKb, out var iterations, out var parallelism))
        {
            return false;
        }

        byte[] salt;
        byte[] expectedHash;
        try
        {
            salt = Convert.FromBase64String(parts[3]);
            expectedHash = Convert.FromBase64String(parts[4]);
        }
        catch (FormatException)
        {
            return false;
        }

        if (salt.Length == 0 || expectedHash.Length == 0)
        {
            return false;
        }

        var actualHash = ComputeHash(password, salt, memoryKb, iterations, parallelism, expectedHash.Length);
        return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
    }

    private static byte[] ComputeHash(
        string password,
        byte[] salt,
        int memorySizeKb,
        int iterations,
        int degreeOfParallelism,
        int outputLength)
    {
        using var argon2 = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memorySizeKb,
            Iterations = iterations,
            DegreeOfParallelism = degreeOfParallelism
        };

        return argon2.GetBytes(outputLength);
    }

    private static bool TryParseParameters(
        string paramSection,
        out int memoryKb,
        out int iterations,
        out int parallelism)
    {
        memoryKb = 0;
        iterations = 0;
        parallelism = 0;

        foreach (var pair in paramSection.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (pair.StartsWith("m=", StringComparison.Ordinal) && int.TryParse(pair[2..], out var m))
            {
                memoryKb = m;
            }
            else if (pair.StartsWith("t=", StringComparison.Ordinal) && int.TryParse(pair[2..], out var t))
            {
                iterations = t;
            }
            else if (pair.StartsWith("p=", StringComparison.Ordinal) && int.TryParse(pair[2..], out var p))
            {
                parallelism = p;
            }
        }

        return memoryKb > 0 && iterations > 0 && parallelism > 0;
    }
}
