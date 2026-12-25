using System.Security.Cryptography;
using System.Text;

namespace TouchTechLab.Security;

public static class PackageIntegrity
{
    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash);
    }

    public static string ComputeBytesSha256(ReadOnlySpan<byte> data)
    {
        byte[] hash = SHA256.HashData(data);
        return Convert.ToHexString(hash);
    }

    public static bool VerifyFileSha256(string filePath, string expectedSha256)
    {
        if (!File.Exists(filePath) || string.IsNullOrWhiteSpace(expectedSha256))
        {
            return false;
        }
        string actual = ComputeFileSha256(filePath);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(actual.ToUpperInvariant()),
            Encoding.ASCII.GetBytes(expectedSha256.Trim().ToUpperInvariant()));
    }
}

/// <summary>
/// Offline HMAC-SHA256 emergency recovery for locked student machines when LAN/Server is unreachable,
/// plus HMAC-SHA256 signing for local persistent lock/policy state files.
/// </summary>
public static class EmergencyRecoveryService
{
    public static string GenerateRecoveryKey()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    }

    public static string GenerateChallengeNonce()
    {
        return Convert.ToHexString(RandomNumberGenerator.GetBytes(4)); // 8 hex chars
    }

    public static string ComputeRecoveryCode(string deviceId, string recoveryKeyBase64, string challengeNonce)
    {
        byte[] key = Convert.FromBase64String(recoveryKeyBase64);
        byte[] message = Encoding.UTF8.GetBytes($"TTL-RECOVERY|{deviceId}|{challengeNonce.Trim().ToUpperInvariant()}");
        byte[] mac = HMACSHA256.HashData(key, message);
        // 8-character uppercase alphanumeric-safe code (40 bits -> 8 hex chars)
        return Convert.ToHexString(mac.AsSpan(0, 4));
    }

    public static bool VerifyRecoveryCode(string deviceId, string recoveryKeyBase64, string challengeNonce, string suppliedCode)
    {
        if (string.IsNullOrWhiteSpace(deviceId) ||
            string.IsNullOrWhiteSpace(recoveryKeyBase64) ||
            string.IsNullOrWhiteSpace(challengeNonce) ||
            string.IsNullOrWhiteSpace(suppliedCode))
        {
            return false;
        }

        string expected = ComputeRecoveryCode(deviceId, recoveryKeyBase64, challengeNonce);
        byte[] a = Encoding.ASCII.GetBytes(expected);
        byte[] b = Encoding.ASCII.GetBytes(suppliedCode.Trim().ToUpperInvariant());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string SignStatePayload(string secretKeyBase64, string payloadJson)
    {
        byte[] key = Convert.FromBase64String(secretKeyBase64);
        byte[] mac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(payloadJson));
        return Convert.ToBase64String(mac);
    }

    public static bool VerifyStatePayload(string secretKeyBase64, string payloadJson, string signatureBase64)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64))
        {
            return false;
        }
        try
        {
            byte[] expected = Convert.FromBase64String(SignStatePayload(secretKeyBase64, payloadJson));
            byte[] actual = Convert.FromBase64String(signatureBase64);
            return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch
        {
            return false;
        }
    }
}
