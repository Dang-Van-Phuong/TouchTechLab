using System.Text.Json;
using Microsoft.Data.Sqlite;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Security;

namespace TouchTechLab.Persistence;

/// <summary>
/// SQLite database context (WAL mode) with schema migrations, default seed data, and live backup/restore.
/// </summary>
public sealed class LabDatabase : IDisposable
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly object _writeLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string DatabasePath => _dbPath;

    public LabDatabase(string dbPath)
    {
        _dbPath = Path.GetFullPath(dbPath);
        string? dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 15
        }.ToString();

        InitializeSchema();
    }

    public SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void InitializeSchema()
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS labs (
    lab_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    building TEXT NOT NULL,
    description TEXT NOT NULL,
    grid_columns INTEGER NOT NULL,
    grid_rows INTEGER NOT NULL,
    active_mode INTEGER NOT NULL,
    created_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS devices (
    device_id TEXT PRIMARY KEY,
    lab_id TEXT NOT NULL,
    machine_name TEXT NOT NULL,
    ip_address TEXT NOT NULL,
    mac_address TEXT NOT NULL,
    cert_thumbprint TEXT NOT NULL,
    device_secret_hash TEXT NOT NULL,
    recovery_key TEXT NOT NULL,
    is_revoked INTEGER NOT NULL DEFAULT 0,
    floor_x INTEGER NOT NULL DEFAULT 0,
    floor_y INTEGER NOT NULL DEFAULT 0,
    lock_state_json TEXT NOT NULL,
    policy_snapshot_json TEXT NOT NULL,
    registered_at_utc TEXT NOT NULL,
    last_seen_at_utc TEXT
);

CREATE TABLE IF NOT EXISTS machine_groups (
    group_id TEXT PRIMARY KEY,
    lab_id TEXT NOT NULL,
    name TEXT NOT NULL,
    leader_device_id TEXT,
    device_ids_json TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS users (
    user_id TEXT PRIMARY KEY,
    username TEXT NOT NULL UNIQUE,
    display_name TEXT NOT NULL,
    role INTEGER NOT NULL,
    password_hash TEXT NOT NULL,
    is_active INTEGER NOT NULL DEFAULT 1,
    assigned_labs_json TEXT NOT NULL,
    created_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS audit_logs (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    timestamp_utc TEXT NOT NULL,
    actor_username TEXT NOT NULL,
    actor_role INTEGER NOT NULL,
    action TEXT NOT NULL,
    target_summary TEXT NOT NULL,
    succeeded INTEGER NOT NULL,
    details TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS lab_mode_profiles (
    profile_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    kind INTEGER NOT NULL,
    json_data TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS wallpapers (
    image_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    file_name TEXT NOT NULL,
    file_path TEXT NOT NULL,
    sha256 TEXT NOT NULL,
    size_bytes INTEGER NOT NULL,
    fit_style INTEGER NOT NULL,
    added_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS software_packages (
    package_id TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    version TEXT NOT NULL,
    json_data TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS attendance (
    attendance_id TEXT PRIMARY KEY,
    lab_id TEXT NOT NULL,
    device_id TEXT NOT NULL,
    machine_name TEXT NOT NULL,
    student_name TEXT NOT NULL,
    student_code TEXT NOT NULL,
    is_present INTEGER NOT NULL,
    checked_in_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS quizzes (
    quiz_id TEXT PRIMARY KEY,
    lab_id TEXT NOT NULL,
    title TEXT NOT NULL,
    json_data TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS quiz_submissions (
    submission_id TEXT PRIMARY KEY,
    quiz_id TEXT NOT NULL,
    device_id TEXT NOT NULL,
    machine_name TEXT NOT NULL,
    student_name TEXT NOT NULL,
    score REAL NOT NULL,
    max_score REAL NOT NULL,
    json_data TEXT NOT NULL,
    submitted_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS file_transfers (
    transfer_id TEXT PRIMARY KEY,
    direction TEXT NOT NULL,
    device_id TEXT NOT NULL,
    machine_name TEXT NOT NULL,
    student_name TEXT NOT NULL,
    relative_path TEXT NOT NULL,
    destination_path TEXT NOT NULL,
    size_bytes INTEGER NOT NULL,
    sha256 TEXT NOT NULL,
    succeeded INTEGER NOT NULL,
    message TEXT NOT NULL,
    completed_at_utc TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS kv_settings (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_devices_lab ON devices(lab_id);
CREATE INDEX IF NOT EXISTS idx_audit_ts ON audit_logs(timestamp_utc DESC);
CREATE INDEX IF NOT EXISTS idx_attendance_lab ON attendance(lab_id);
CREATE INDEX IF NOT EXISTS idx_quiz_sub_quiz ON quiz_submissions(quiz_id);
";
            cmd.ExecuteNonQuery();
        }

        EnsureDefaultSeedData();
    }

    private void EnsureDefaultSeedData()
    {
        if (GetLabs().Count == 0)
        {
            UpsertLab(new LabRoom
            {
                LabId = "lab-01",
                Name = "Phòng Máy 01 - Tin học",
                Building = "Khu A - Tầng 2",
                Description = "Phòng thực hành tin học mặc định (50-100 máy)",
                GridColumns = 6,
                GridRows = 5,
                ActiveMode = LabModeKind.Study
            });
        }

        if (GetLabModeProfiles().Count == 0)
        {
            foreach (var profile in CreateBuiltInLabModeProfiles())
            {
                UpsertLabModeProfile(profile);
            }
        }
    }

    public static IReadOnlyList<LabModeProfile> CreateBuiltInLabModeProfiles() => new[]
    {
        new LabModeProfile
        {
            ProfileId = "mode-study",
            Name = "Chế độ Học tập",
            Kind = LabModeKind.Study,
            Description = "Cho phép website học tập đã duyệt, chặn trò chơi và chặn cài đặt phần mềm trên ổ C & D.",
            Internet = new InternetPolicy { Mode = InternetPolicyMode.AllowListOnly, AllowedDomains = new() { "edu.vn", "wikipedia.org" } },
            Applications = new ApplicationPolicy { Mode = ApplicationPolicyMode.BlockList, BlockedProcesses = new() { "steam", "epicgameslauncher", "robloxplayerbeta" }, BlockPortableApps = true },
            InstallRestriction = new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.BlockBothCAndD, EnforcementMode = PolicyEnforcementMode.Enforce },
            Devices = new DeviceControlPolicy { BlockUsbStorage = false, BlockWebcam = false }
        },
        new LabModeProfile
        {
            ProfileId = "mode-practice",
            Name = "Chế độ Thực hành",
            Kind = LabModeKind.Practice,
            Description = "Cho phép Internet có bộ lọc, chặn cài đặt trái phép ổ C & D, mở công cụ lập trình và văn phòng.",
            Internet = new InternetPolicy { Mode = InternetPolicyMode.BlockList, BlockedDomains = new() { "facebook.com", "tiktok.com", "youtube.com" } },
            Applications = new ApplicationPolicy { Mode = ApplicationPolicyMode.BlockList, BlockedProcesses = new() { "steam", "robloxplayerbeta" } },
            InstallRestriction = new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.BlockBothCAndD, EnforcementMode = PolicyEnforcementMode.Enforce },
            Devices = new DeviceControlPolicy { BlockUsbStorage = false }
        },
        new LabModeProfile
        {
            ProfileId = "mode-exam",
            Name = "Chế độ Kiểm tra",
            Kind = LabModeKind.Exam,
            Description = "Chặn toàn bộ Internet (giữ mạng LAN), chặn USB lưu trữ, chặn cài đặt ổ C & D, chỉ cho phép ứng dụng thi.",
            Internet = new InternetPolicy { Mode = InternetPolicyMode.BlockAll, PreserveTeacherLanConnection = true },
            Applications = new ApplicationPolicy { Mode = ApplicationPolicyMode.AllowListOnly, AllowedProcesses = new() { "TouchTechLab.Student.Tray", "msedge", "chrome", "notepad" }, BlockPortableApps = true },
            InstallRestriction = new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.BlockBothCAndD, EnforcementMode = PolicyEnforcementMode.Enforce },
            Devices = new DeviceControlPolicy { BlockUsbStorage = true, BlockUsbDataCopy = true, BlockPrinters = true }
        },
        new LabModeProfile
        {
            ProfileId = "mode-maintenance",
            Name = "Chế độ Bảo trì",
            Kind = LabModeKind.Maintenance,
            Description = "Cho phép kỹ thuật viên cài đặt, cập nhật phần mềm và truy cập thiết bị ngoại vi.",
            Internet = new InternetPolicy { Mode = InternetPolicyMode.AllowAll },
            Applications = new ApplicationPolicy { Mode = ApplicationPolicyMode.AllowAll },
            InstallRestriction = new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.AllowAll, EnforcementMode = PolicyEnforcementMode.AuditOnly },
            Devices = new DeviceControlPolicy { BlockUsbStorage = false, BlockPrinters = false, BlockWebcam = false }
        },
        new LabModeProfile
        {
            ProfileId = "mode-free",
            Name = "Chế độ Tự do",
            Kind = LabModeKind.Free,
            Description = "Cho phép truy cập Internet và ứng dụng thông thường, vẫn giữ bảo vệ cài đặt hệ thống cơ bản.",
            Internet = new InternetPolicy { Mode = InternetPolicyMode.AllowAll },
            Applications = new ApplicationPolicy { Mode = ApplicationPolicyMode.AllowAll },
            InstallRestriction = new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.AllowAll, EnforcementMode = PolicyEnforcementMode.AuditOnly },
            Devices = new DeviceControlPolicy { BlockUsbStorage = false }
        }
    };

    // --- Labs ---
    public void UpsertLab(LabRoom lab)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO labs (lab_id, name, building, description, grid_columns, grid_rows, active_mode, created_at_utc)
VALUES ($id, $name, $building, $desc, $cols, $rows, $mode, $created)
ON CONFLICT(lab_id) DO UPDATE SET
    name = excluded.name,
    building = excluded.building,
    description = excluded.description,
    grid_columns = excluded.grid_columns,
    grid_rows = excluded.grid_rows,
    active_mode = excluded.active_mode;";
            cmd.Parameters.AddWithValue("$id", lab.LabId);
            cmd.Parameters.AddWithValue("$name", lab.Name);
            cmd.Parameters.AddWithValue("$building", lab.Building);
            cmd.Parameters.AddWithValue("$desc", lab.Description);
            cmd.Parameters.AddWithValue("$cols", lab.GridColumns);
            cmd.Parameters.AddWithValue("$rows", lab.GridRows);
            cmd.Parameters.AddWithValue("$mode", (int)lab.ActiveMode);
            cmd.Parameters.AddWithValue("$created", lab.CreatedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public List<LabRoom> GetLabs()
    {
        var list = new List<LabRoom>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT lab_id, name, building, description, grid_columns, grid_rows, active_mode, created_at_utc FROM labs ORDER BY name;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new LabRoom
            {
                LabId = r.GetString(0),
                Name = r.GetString(1),
                Building = r.GetString(2),
                Description = r.GetString(3),
                GridColumns = r.GetInt32(4),
                GridRows = r.GetInt32(5),
                ActiveMode = (LabModeKind)r.GetInt32(6),
                CreatedAtUtc = DateTime.Parse(r.GetString(7)).ToUniversalTime()
            });
        }
        return list;
    }

    public void DeleteLab(string labId)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM labs WHERE lab_id = $id;";
            cmd.Parameters.AddWithValue("$id", labId);
            cmd.ExecuteNonQuery();
        }
    }

    // --- Devices & Policies ---
    public void UpsertDevice(StudentDevice device, PolicySnapshot? snapshot = null)
    {
        lock (_writeLock)
        {
            var policyJson = JsonSerializer.Serialize(snapshot ?? new PolicySnapshot { LockState = device.LockState }, JsonOptions);
            var lockJson = JsonSerializer.Serialize(device.LockState, JsonOptions);
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO devices (device_id, lab_id, machine_name, ip_address, mac_address, cert_thumbprint, device_secret_hash, recovery_key, is_revoked, floor_x, floor_y, lock_state_json, policy_snapshot_json, registered_at_utc, last_seen_at_utc)
VALUES ($id, $lab, $name, $ip, $mac, $thumb, $secret, $recKey, $revoked, $fx, $fy, $lockJson, $policyJson, $reg, $seen)
ON CONFLICT(device_id) DO UPDATE SET
    lab_id = excluded.lab_id,
    machine_name = excluded.machine_name,
    ip_address = excluded.ip_address,
    mac_address = excluded.mac_address,
    cert_thumbprint = excluded.cert_thumbprint,
    device_secret_hash = excluded.device_secret_hash,
    recovery_key = excluded.recovery_key,
    is_revoked = excluded.is_revoked,
    floor_x = excluded.floor_x,
    floor_y = excluded.floor_y,
    lock_state_json = excluded.lock_state_json,
    policy_snapshot_json = excluded.policy_snapshot_json,
    last_seen_at_utc = excluded.last_seen_at_utc;";
            cmd.Parameters.AddWithValue("$id", device.DeviceId);
            cmd.Parameters.AddWithValue("$lab", device.LabId);
            cmd.Parameters.AddWithValue("$name", device.MachineName);
            cmd.Parameters.AddWithValue("$ip", device.IpAddress);
            cmd.Parameters.AddWithValue("$mac", device.MacAddress);
            cmd.Parameters.AddWithValue("$thumb", device.CertThumbprint);
            cmd.Parameters.AddWithValue("$secret", device.DeviceSecretHash);
            cmd.Parameters.AddWithValue("$recKey", device.RecoveryKeyEncrypted);
            cmd.Parameters.AddWithValue("$revoked", device.IsRevoked ? 1 : 0);
            cmd.Parameters.AddWithValue("$fx", device.FloorX);
            cmd.Parameters.AddWithValue("$fy", device.FloorY);
            cmd.Parameters.AddWithValue("$lockJson", lockJson);
            cmd.Parameters.AddWithValue("$policyJson", policyJson);
            cmd.Parameters.AddWithValue("$reg", device.RegisteredAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$seen", device.LastSeenAtUtc?.ToString("O") ?? (object)DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public (StudentDevice Device, PolicySnapshot Policy)? GetDeviceWithPolicy(string deviceId)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT device_id, lab_id, machine_name, ip_address, mac_address, cert_thumbprint, device_secret_hash, recovery_key, is_revoked, floor_x, floor_y, lock_state_json, policy_snapshot_json, registered_at_utc, last_seen_at_utc
FROM devices WHERE device_id = $id;";
        cmd.Parameters.AddWithValue("$id", deviceId);
        using var r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        return ReadDeviceRow(r);
    }

    public List<(StudentDevice Device, PolicySnapshot Policy)> GetAllDevicesWithPolicies(string? labId = null)
    {
        var list = new List<(StudentDevice, PolicySnapshot)>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (string.IsNullOrEmpty(labId))
        {
            cmd.CommandText = @"SELECT device_id, lab_id, machine_name, ip_address, mac_address, cert_thumbprint, device_secret_hash, recovery_key, is_revoked, floor_x, floor_y, lock_state_json, policy_snapshot_json, registered_at_utc, last_seen_at_utc FROM devices ORDER BY machine_name;";
        }
        else
        {
            cmd.CommandText = @"SELECT device_id, lab_id, machine_name, ip_address, mac_address, cert_thumbprint, device_secret_hash, recovery_key, is_revoked, floor_x, floor_y, lock_state_json, policy_snapshot_json, registered_at_utc, last_seen_at_utc FROM devices WHERE lab_id = $lab ORDER BY machine_name;";
            cmd.Parameters.AddWithValue("$lab", labId);
        }
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(ReadDeviceRow(r));
        }
        return list;
    }

    private static (StudentDevice, PolicySnapshot) ReadDeviceRow(SqliteDataReader r)
    {
        var lockState = JsonSerializer.Deserialize<PersistentLockState>(r.GetString(11), JsonOptions) ?? new PersistentLockState();
        var policy = JsonSerializer.Deserialize<PolicySnapshot>(r.GetString(12), JsonOptions) ?? new PolicySnapshot();
        var dev = new StudentDevice
        {
            DeviceId = r.GetString(0),
            LabId = r.GetString(1),
            MachineName = r.GetString(2),
            IpAddress = r.GetString(3),
            MacAddress = r.GetString(4),
            CertThumbprint = r.GetString(5),
            DeviceSecretHash = r.GetString(6),
            RecoveryKeyEncrypted = r.GetString(7),
            IsRevoked = r.GetInt32(8) == 1,
            FloorX = r.GetInt32(9),
            FloorY = r.GetInt32(10),
            LockState = lockState,
            Status = r.GetInt32(8) == 1 ? MachineStatus.Revoked : MachineStatus.Offline,
            RegisteredAtUtc = DateTime.Parse(r.GetString(13)).ToUniversalTime(),
            LastSeenAtUtc = r.IsDBNull(14) ? null : DateTime.Parse(r.GetString(14)).ToUniversalTime()
        };
        return (dev, policy with { LockState = lockState });
    }

    public void UpdateDeviceFloorPosition(string deviceId, int x, int y)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE devices SET floor_x = $x, floor_y = $y WHERE device_id = $id;";
            cmd.Parameters.AddWithValue("$x", x);
            cmd.Parameters.AddWithValue("$y", y);
            cmd.Parameters.AddWithValue("$id", deviceId);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetDeviceRevoked(string deviceId, bool revoked)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE devices SET is_revoked = $rev WHERE device_id = $id;";
            cmd.Parameters.AddWithValue("$rev", revoked ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", deviceId);
            cmd.ExecuteNonQuery();
        }
    }

    public void UpdateDevicePolicy(string deviceId, PolicySnapshot snapshot)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE devices SET lock_state_json = $lock, policy_snapshot_json = $policy WHERE device_id = $id;";
            cmd.Parameters.AddWithValue("$lock", JsonSerializer.Serialize(snapshot.LockState, JsonOptions));
            cmd.Parameters.AddWithValue("$policy", JsonSerializer.Serialize(snapshot, JsonOptions));
            cmd.Parameters.AddWithValue("$id", deviceId);
            cmd.ExecuteNonQuery();
        }
    }

    // --- Machine Groups ---
    public void UpsertGroup(MachineGroup group)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO machine_groups (group_id, lab_id, name, leader_device_id, device_ids_json)
VALUES ($id, $lab, $name, $leader, $ids)
ON CONFLICT(group_id) DO UPDATE SET
    name = excluded.name,
    leader_device_id = excluded.leader_device_id,
    device_ids_json = excluded.device_ids_json;";
            cmd.Parameters.AddWithValue("$id", group.GroupId);
            cmd.Parameters.AddWithValue("$lab", group.LabId);
            cmd.Parameters.AddWithValue("$name", group.Name);
            cmd.Parameters.AddWithValue("$leader", group.LeaderDeviceId ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(group.DeviceIds, JsonOptions));
            cmd.ExecuteNonQuery();
        }
    }

    public List<MachineGroup> GetGroups(string labId)
    {
        var list = new List<MachineGroup>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT group_id, lab_id, name, leader_device_id, device_ids_json FROM machine_groups WHERE lab_id = $lab ORDER BY name;";
        cmd.Parameters.AddWithValue("$lab", labId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new MachineGroup
            {
                GroupId = r.GetString(0),
                LabId = r.GetString(1),
                Name = r.GetString(2),
                LeaderDeviceId = r.IsDBNull(3) ? null : r.GetString(3),
                DeviceIds = JsonSerializer.Deserialize<List<string>>(r.GetString(4), JsonOptions) ?? new()
            });
        }
        return list;
    }

    // --- Users & Auth (Multi-Teacher Google Account + 1 Room / Teacher) ---
    private void EnsureExtendedUserColumns(SqliteConnection conn)
    {
        string[] alters =
        {
            "ALTER TABLE users ADD COLUMN google_email TEXT NOT NULL DEFAULT '';",
            "ALTER TABLE users ADD COLUMN google_sub TEXT NOT NULL DEFAULT '';",
            "ALTER TABLE users ADD COLUMN assigned_room_name TEXT NOT NULL DEFAULT 'PHONG-MAY-01';",
            "ALTER TABLE users ADD COLUMN school_name TEXT NOT NULL DEFAULT '';",
            "ALTER TABLE users ADD COLUMN province TEXT NOT NULL DEFAULT '';",
            "ALTER TABLE users ADD COLUMN max_managed_labs INTEGER NOT NULL DEFAULT 1;",
            "ALTER TABLE users ADD COLUMN last_login_utc TEXT;"
        };
        foreach (string sql in alters)
        {
            try
            {
                using var alterCmd = conn.CreateCommand();
                alterCmd.CommandText = sql;
                alterCmd.ExecuteNonQuery();
            }
            catch { /* Column already exists */ }
        }
    }

    private static UserAccount ReadUserRow(SqliteDataReader r) => new()
    {
        UserId = r.GetString(0),
        Username = r.GetString(1),
        DisplayName = r.GetString(2),
        Role = (UserRole)r.GetInt32(3),
        PasswordHash = r.GetString(4),
        IsActive = r.GetInt32(5) == 1,
        AssignedLabIds = JsonSerializer.Deserialize<List<string>>(r.GetString(6), JsonOptions) ?? new(),
        CreatedAtUtc = DateTime.Parse(r.GetString(7)).ToUniversalTime(),
        GoogleEmail = r.IsDBNull(8) ? string.Empty : r.GetString(8),
        GoogleSubjectId = r.IsDBNull(9) ? string.Empty : r.GetString(9),
        AssignedRoomName = r.IsDBNull(10) || string.IsNullOrWhiteSpace(r.GetString(10)) ? "PHONG-MAY-01" : r.GetString(10),
        SchoolName = r.IsDBNull(11) ? string.Empty : r.GetString(11),
        Province = r.IsDBNull(12) ? string.Empty : r.GetString(12),
        MaxManagedLabs = r.IsDBNull(13) ? 1 : Math.Max(1, r.GetInt32(13)),
        LastLoginAtUtc = r.IsDBNull(14) || string.IsNullOrWhiteSpace(r.GetString(14))
            ? null
            : DateTime.Parse(r.GetString(14)).ToUniversalTime()
    };

    private const string SelectUserColumnsSql =
        "SELECT user_id, username, display_name, role, password_hash, is_active, assigned_labs_json, created_at_utc, google_email, google_sub, assigned_room_name, school_name, province, max_managed_labs, last_login_utc FROM users";

    public void UpsertUser(UserAccount user)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            EnsureExtendedUserColumns(conn);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO users (user_id, username, display_name, role, password_hash, is_active, assigned_labs_json, created_at_utc, google_email, google_sub, assigned_room_name, school_name, province, max_managed_labs, last_login_utc)
VALUES ($id, $user, $display, $role, $hash, $active, $labs, $created, $gmail, $gsub, $room, $school, $prov, $maxLabs, $lastLogin)
ON CONFLICT(user_id) DO UPDATE SET
    display_name = excluded.display_name,
    role = excluded.role,
    password_hash = excluded.password_hash,
    is_active = excluded.is_active,
    assigned_labs_json = excluded.assigned_labs_json,
    google_email = excluded.google_email,
    google_sub = excluded.google_sub,
    assigned_room_name = excluded.assigned_room_name,
    school_name = excluded.school_name,
    province = excluded.province,
    max_managed_labs = excluded.max_managed_labs,
    last_login_utc = excluded.last_login_utc;";
            cmd.Parameters.AddWithValue("$id", user.UserId);
            cmd.Parameters.AddWithValue("$user", user.Username);
            cmd.Parameters.AddWithValue("$display", user.DisplayName);
            cmd.Parameters.AddWithValue("$role", (int)user.Role);
            cmd.Parameters.AddWithValue("$hash", user.PasswordHash);
            cmd.Parameters.AddWithValue("$active", user.IsActive ? 1 : 0);
            cmd.Parameters.AddWithValue("$labs", JsonSerializer.Serialize(user.AssignedLabIds, JsonOptions));
            cmd.Parameters.AddWithValue("$created", user.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$gmail", user.GoogleEmail ?? string.Empty);
            cmd.Parameters.AddWithValue("$gsub", user.GoogleSubjectId ?? string.Empty);
            cmd.Parameters.AddWithValue("$room", string.IsNullOrWhiteSpace(user.AssignedRoomName) ? "PHONG-MAY-01" : user.AssignedRoomName.Trim());
            cmd.Parameters.AddWithValue("$school", user.SchoolName ?? string.Empty);
            cmd.Parameters.AddWithValue("$prov", user.Province ?? string.Empty);
            cmd.Parameters.AddWithValue("$maxLabs", Math.Max(1, user.MaxManagedLabs));
            cmd.Parameters.AddWithValue("$lastLogin", user.LastLoginAtUtc?.ToString("O") ?? (object)DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public UserAccount? FindUserByUsername(string username)
    {
        using var conn = OpenConnection();
        EnsureExtendedUserColumns(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"{SelectUserColumnsSql} WHERE LOWER(username) = LOWER($u);";
        cmd.Parameters.AddWithValue("$u", username);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadUserRow(r) : null;
    }

    public UserAccount? FindUserByGoogleEmail(string email)
    {
        using var conn = OpenConnection();
        EnsureExtendedUserColumns(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"{SelectUserColumnsSql} WHERE LOWER(google_email) = LOWER($e) OR LOWER(username) = LOWER($e);";
        cmd.Parameters.AddWithValue("$e", email);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadUserRow(r) : null;
    }

    public List<UserAccount> GetUsers()
    {
        var list = new List<UserAccount>();
        using var conn = OpenConnection();
        EnsureExtendedUserColumns(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"{SelectUserColumnsSql} ORDER BY created_at_utc DESC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(ReadUserRow(r));
        }
        return list;
    }

    public void SetUserActive(string userId, bool isActive)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE users SET is_active = $a WHERE user_id = $id;";
            cmd.Parameters.AddWithValue("$a", isActive ? 1 : 0);
            cmd.Parameters.AddWithValue("$id", userId);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteUser(string userId)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM users WHERE user_id = $id;";
            cmd.Parameters.AddWithValue("$id", userId);
            cmd.ExecuteNonQuery();
        }
    }

    public AuthenticatedSession? AuthenticateUser(string username, string password)
    {
        var user = FindUserByUsername(username);
        if (user is null || !user.IsActive) return null;
        if (!PasswordHasher.VerifyPassword(password, user.PasswordHash)) return null;

        return new AuthenticatedSession(
            Guid.NewGuid().ToString("N"),
            user.UserId,
            user.Username,
            user.DisplayName,
            user.Role,
            RbacPolicy.GetPermissionsForRole(user.Role),
            DateTime.UtcNow);
    }

    // --- Audit Logs ---
    public void AppendAuditLog(AuditLogEntry entry)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO audit_logs (timestamp_utc, actor_username, actor_role, action, target_summary, succeeded, details)
VALUES ($ts, $actor, $role, $action, $target, $ok, $details);";
            cmd.Parameters.AddWithValue("$ts", entry.TimestampUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$actor", entry.ActorUsername);
            cmd.Parameters.AddWithValue("$role", (int)entry.ActorRole);
            cmd.Parameters.AddWithValue("$action", entry.Action);
            cmd.Parameters.AddWithValue("$target", entry.TargetSummary);
            cmd.Parameters.AddWithValue("$ok", entry.Succeeded ? 1 : 0);
            cmd.Parameters.AddWithValue("$details", entry.Details);
            cmd.ExecuteNonQuery();
        }
    }

    public List<AuditLogEntry> GetAuditLogs(int limit = 200)
    {
        var list = new List<AuditLogEntry>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, timestamp_utc, actor_username, actor_role, action, target_summary, succeeded, details FROM audit_logs ORDER BY id DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$lim", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AuditLogEntry
            {
                Id = r.GetInt64(0),
                TimestampUtc = DateTime.Parse(r.GetString(1)).ToUniversalTime(),
                ActorUsername = r.GetString(2),
                ActorRole = (UserRole)r.GetInt32(3),
                Action = r.GetString(4),
                TargetSummary = r.GetString(5),
                Succeeded = r.GetInt32(6) == 1,
                Details = r.GetString(7)
            });
        }
        return list;
    }

    // --- Lab Mode Profiles ---
    public void UpsertLabModeProfile(LabModeProfile profile)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO lab_mode_profiles (profile_id, name, kind, json_data)
VALUES ($id, $name, $kind, $json)
ON CONFLICT(profile_id) DO UPDATE SET name = excluded.name, kind = excluded.kind, json_data = excluded.json_data;";
            cmd.Parameters.AddWithValue("$id", profile.ProfileId);
            cmd.Parameters.AddWithValue("$name", profile.Name);
            cmd.Parameters.AddWithValue("$kind", (int)profile.Kind);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(profile, JsonOptions));
            cmd.ExecuteNonQuery();
        }
    }

    public List<LabModeProfile> GetLabModeProfiles()
    {
        var list = new List<LabModeProfile>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_data FROM lab_mode_profiles ORDER BY kind, name;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var p = JsonSerializer.Deserialize<LabModeProfile>(r.GetString(0), JsonOptions);
            if (p is not null) list.Add(p);
        }
        return list;
    }

    // --- Wallpapers ---
    public void UpsertWallpaper(WallpaperLibraryItem item)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO wallpapers (image_id, name, file_name, file_path, sha256, size_bytes, fit_style, added_at_utc)
VALUES ($id, $name, $fn, $path, $sha, $sz, $fit, $ts)
ON CONFLICT(image_id) DO UPDATE SET name = excluded.name, file_path = excluded.file_path, fit_style = excluded.fit_style;";
            cmd.Parameters.AddWithValue("$id", item.ImageId);
            cmd.Parameters.AddWithValue("$name", item.Name);
            cmd.Parameters.AddWithValue("$fn", item.FileName);
            cmd.Parameters.AddWithValue("$path", item.FilePath);
            cmd.Parameters.AddWithValue("$sha", item.Sha256);
            cmd.Parameters.AddWithValue("$sz", item.SizeBytes);
            cmd.Parameters.AddWithValue("$fit", (int)item.DefaultFitStyle);
            cmd.Parameters.AddWithValue("$ts", item.AddedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public List<WallpaperLibraryItem> GetWallpapers()
    {
        var list = new List<WallpaperLibraryItem>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT image_id, name, file_name, file_path, sha256, size_bytes, fit_style, added_at_utc FROM wallpapers ORDER BY added_at_utc DESC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new WallpaperLibraryItem(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetInt64(5), (WallpaperFitStyle)r.GetInt32(6),
                DateTime.Parse(r.GetString(7)).ToUniversalTime()));
        }
        return list;
    }

    // --- Approved Software Packages ---
    public void UpsertApprovedPackage(ApprovedSoftwarePackage pkg)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO software_packages (package_id, name, version, json_data)
VALUES ($id, $name, $ver, $json)
ON CONFLICT(package_id) DO UPDATE SET name = excluded.name, version = excluded.version, json_data = excluded.json_data;";
            cmd.Parameters.AddWithValue("$id", pkg.PackageId);
            cmd.Parameters.AddWithValue("$name", pkg.Name);
            cmd.Parameters.AddWithValue("$ver", pkg.Version);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(pkg, JsonOptions));
            cmd.ExecuteNonQuery();
        }
    }

    public List<ApprovedSoftwarePackage> GetApprovedPackages()
    {
        var list = new List<ApprovedSoftwarePackage>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_data FROM software_packages ORDER BY name, version;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var p = JsonSerializer.Deserialize<ApprovedSoftwarePackage>(r.GetString(0), JsonOptions);
            if (p is not null) list.Add(p);
        }
        return list;
    }

    // --- Attendance, Quizzes, File Transfers ---
    public void RecordAttendance(AttendanceRecord rec)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT OR REPLACE INTO attendance (attendance_id, lab_id, device_id, machine_name, student_name, student_code, is_present, checked_in_at_utc)
VALUES ($id, $lab, $dev, $m, $sn, $sc, $p, $ts);";
            cmd.Parameters.AddWithValue("$id", rec.AttendanceId);
            cmd.Parameters.AddWithValue("$lab", rec.LabId);
            cmd.Parameters.AddWithValue("$dev", rec.DeviceId);
            cmd.Parameters.AddWithValue("$m", rec.MachineName);
            cmd.Parameters.AddWithValue("$sn", rec.StudentName);
            cmd.Parameters.AddWithValue("$sc", rec.StudentCode);
            cmd.Parameters.AddWithValue("$p", rec.IsPresent ? 1 : 0);
            cmd.Parameters.AddWithValue("$ts", rec.CheckedInAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public List<AttendanceRecord> GetAttendance(string labId)
    {
        var list = new List<AttendanceRecord>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT attendance_id, lab_id, device_id, machine_name, student_name, student_code, is_present, checked_in_at_utc FROM attendance WHERE lab_id = $lab ORDER BY checked_in_at_utc DESC;";
        cmd.Parameters.AddWithValue("$lab", labId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AttendanceRecord(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), r.GetInt32(6) == 1,
                DateTime.Parse(r.GetString(7)).ToUniversalTime()));
        }
        return list;
    }

    public void SaveQuiz(QuizDefinition quiz)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT INTO quizzes (quiz_id, lab_id, title, json_data)
VALUES ($id, $lab, $title, $json)
ON CONFLICT(quiz_id) DO UPDATE SET title = excluded.title, json_data = excluded.json_data;";
            cmd.Parameters.AddWithValue("$id", quiz.QuizId);
            cmd.Parameters.AddWithValue("$lab", quiz.LabId);
            cmd.Parameters.AddWithValue("$title", quiz.Title);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(quiz, JsonOptions));
            cmd.ExecuteNonQuery();
        }
    }

    public List<QuizDefinition> GetQuizzes(string? labId = null)
    {
        var list = new List<QuizDefinition>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        if (string.IsNullOrEmpty(labId))
        {
            cmd.CommandText = "SELECT json_data FROM quizzes ORDER BY title;";
        }
        else
        {
            cmd.CommandText = "SELECT json_data FROM quizzes WHERE lab_id = $lab ORDER BY title;";
            cmd.Parameters.AddWithValue("$lab", labId);
        }
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var q = JsonSerializer.Deserialize<QuizDefinition>(r.GetString(0), JsonOptions);
            if (q is not null) list.Add(q);
        }
        return list;
    }

    public void SaveQuizSubmission(QuizSubmission sub)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT OR REPLACE INTO quiz_submissions (submission_id, quiz_id, device_id, machine_name, student_name, score, max_score, json_data, submitted_at_utc)
VALUES ($id, $qid, $dev, $m, $sn, $score, $max, $json, $ts);";
            cmd.Parameters.AddWithValue("$id", sub.SubmissionId);
            cmd.Parameters.AddWithValue("$qid", sub.QuizId);
            cmd.Parameters.AddWithValue("$dev", sub.DeviceId);
            cmd.Parameters.AddWithValue("$m", sub.MachineName);
            cmd.Parameters.AddWithValue("$sn", sub.StudentName);
            cmd.Parameters.AddWithValue("$score", sub.Score);
            cmd.Parameters.AddWithValue("$max", sub.MaxScore);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(sub, JsonOptions));
            cmd.Parameters.AddWithValue("$ts", sub.SubmittedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public List<QuizSubmission> GetQuizSubmissions(string quizId)
    {
        var list = new List<QuizSubmission>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT json_data FROM quiz_submissions WHERE quiz_id = $qid ORDER BY submitted_at_utc DESC;";
        cmd.Parameters.AddWithValue("$qid", quizId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var s = JsonSerializer.Deserialize<QuizSubmission>(r.GetString(0), JsonOptions);
            if (s is not null) list.Add(s);
        }
        return list;
    }

    public void RecordFileTransfer(FileTransferRecord rec)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
INSERT OR REPLACE INTO file_transfers (transfer_id, direction, device_id, machine_name, student_name, relative_path, destination_path, size_bytes, sha256, succeeded, message, completed_at_utc)
VALUES ($id, $dir, $dev, $m, $sn, $rel, $dest, $sz, $sha, $ok, $msg, $ts);";
            cmd.Parameters.AddWithValue("$id", rec.TransferId);
            cmd.Parameters.AddWithValue("$dir", rec.Direction);
            cmd.Parameters.AddWithValue("$dev", rec.DeviceId);
            cmd.Parameters.AddWithValue("$m", rec.MachineName);
            cmd.Parameters.AddWithValue("$sn", rec.StudentName);
            cmd.Parameters.AddWithValue("$rel", rec.RelativePath);
            cmd.Parameters.AddWithValue("$dest", rec.DestinationPath);
            cmd.Parameters.AddWithValue("$sz", rec.SizeBytes);
            cmd.Parameters.AddWithValue("$sha", rec.Sha256);
            cmd.Parameters.AddWithValue("$ok", rec.Succeeded ? 1 : 0);
            cmd.Parameters.AddWithValue("$msg", rec.Message);
            cmd.Parameters.AddWithValue("$ts", rec.CompletedAtUtc.ToString("O"));
            cmd.ExecuteNonQuery();
        }
    }

    public List<FileTransferRecord> GetFileTransfers(int limit = 200)
    {
        var list = new List<FileTransferRecord>();
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT transfer_id, direction, device_id, machine_name, student_name, relative_path, destination_path, size_bytes, sha256, succeeded, message, completed_at_utc FROM file_transfers ORDER BY completed_at_utc DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$lim", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new FileTransferRecord(
                r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), r.GetString(6), r.GetInt64(7),
                r.GetString(8), r.GetInt32(9) == 1, r.GetString(10),
                DateTime.Parse(r.GetString(11)).ToUniversalTime()));
        }
        return list;
    }

    public void SetSetting(string key, string value)
    {
        lock (_writeLock)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO kv_settings (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
    }

    public string? GetSetting(string key)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM kv_settings WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        var val = cmd.ExecuteScalar();
        return val is null || val == DBNull.Value ? null : Convert.ToString(val);
    }

    // --- Safe Live Backup & Restore ---
    public void BackupTo(string backupFilePath)
    {
        lock (_writeLock)
        {
            string? dir = Path.GetDirectoryName(backupFilePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            if (File.Exists(backupFilePath)) File.Delete(backupFilePath);

            using var source = OpenConnection();
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = backupFilePath,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString());
            dest.Open();
            source.BackupDatabase(dest);
        }
    }

    public void RestoreFrom(string backupFilePath)
    {
        if (!File.Exists(backupFilePath))
        {
            throw new FileNotFoundException("Không tìm thấy tệp sao lưu cơ sở dữ liệu.", backupFilePath);
        }

        lock (_writeLock)
        {
            using var source = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = backupFilePath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
            source.Open();
            using var dest = OpenConnection();
            source.BackupDatabase(dest);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
    }
}
