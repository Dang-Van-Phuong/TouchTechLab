using System.Text.Json;
using TouchTechLab.Core.Interfaces;
using TouchTechLab.Core.Models;
using TouchTechLab.Security;

namespace TouchTechLab.Agent.Core;

/// <summary>
/// Persists Student Agent policies and lock state locally with an HMAC-SHA256 integrity seal.
/// Guarantees that a locked machine remains locked across network outages, Teacher Console exits, and reboots.
/// </summary>
public sealed class SignedLocalPolicyStore : ILocalPolicyStateStore
{
    private readonly string _stateFilePath;
    private readonly string _keyFilePath;
    private readonly string _credentialsFilePath;
    private readonly object _lock = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private sealed record SealedEnvelope(string PayloadJson, string HmacBase64);

    public sealed record AgentCredentials(
        string DeviceId,
        string? DeviceSecret,
        string? RecoveryKey,
        string? PinnedServerThumbprint);

    public SignedLocalPolicyStore(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _stateFilePath = Path.Combine(dataDirectory, "policy_state.json");
        _keyFilePath = Path.Combine(dataDirectory, "local_seal.key");
        _credentialsFilePath = Path.Combine(dataDirectory, "agent_identity.json");
    }

    private string GetOrCreateSealKey()
    {
        if (File.Exists(_keyFilePath))
        {
            return File.ReadAllText(_keyFilePath).Trim();
        }
        string key = EmergencyRecoveryService.GenerateRecoveryKey();
        File.WriteAllText(_keyFilePath, key);
        return key;
    }

    public PolicySnapshot Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_stateFilePath))
            {
                return new PolicySnapshot();
            }

            try
            {
                string raw = File.ReadAllText(_stateFilePath);
                var env = JsonSerializer.Deserialize<SealedEnvelope>(raw, JsonOptions);
                if (env is null) return new PolicySnapshot();

                string key = GetOrCreateSealKey();
                if (!EmergencyRecoveryService.VerifyStatePayload(key, env.PayloadJson, env.HmacBase64))
                {
                    // Tampered local state detected -> fail closed (preserve lock safety until server re-sync)
                    return new PolicySnapshot
                    {
                        LockState = new PersistentLockState
                        {
                            IsInputLocked = true,
                            IsScreenBlanked = false,
                            LockMessage = "Phát hiện thay đổi trái phép tệp trạng thái cục bộ. Chờ giáo viên xác nhận."
                        }
                    };
                }

                return JsonSerializer.Deserialize<PolicySnapshot>(env.PayloadJson, JsonOptions) ?? new PolicySnapshot();
            }
            catch
            {
                return new PolicySnapshot();
            }
        }
    }

    public void Save(PolicySnapshot snapshot)
    {
        lock (_lock)
        {
            string key = GetOrCreateSealKey();
            string payloadJson = JsonSerializer.Serialize(snapshot, JsonOptions);
            string hmac = EmergencyRecoveryService.SignStatePayload(key, payloadJson);
            string envelopeJson = JsonSerializer.Serialize(new SealedEnvelope(payloadJson, hmac), JsonOptions);

            string tmp = _stateFilePath + ".tmp";
            File.WriteAllText(tmp, envelopeJson);
            File.Move(tmp, _stateFilePath, overwrite: true);
        }
    }

    public AgentCredentials? LoadCredentials()
    {
        lock (_lock)
        {
            if (!File.Exists(_credentialsFilePath)) return null;
            try
            {
                return JsonSerializer.Deserialize<AgentCredentials>(File.ReadAllText(_credentialsFilePath), JsonOptions);
            }
            catch { return null; }
        }
    }

    public void SaveCredentials(AgentCredentials creds)
    {
        lock (_lock)
        {
            string tmp = _credentialsFilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(creds, JsonOptions));
            File.Move(tmp, _credentialsFilePath, overwrite: true);
        }
    }
}
