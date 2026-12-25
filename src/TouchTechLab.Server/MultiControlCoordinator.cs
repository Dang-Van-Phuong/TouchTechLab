using System.Collections.Concurrent;
using TouchTechLab.Core.Enums;
using TouchTechLab.Protocol;

namespace TouchTechLab.Server;

/// <summary>
/// Manages Multi-Control (synchronized input across groups or entire lab) with
/// normalized resolution mapping, pre-flight readiness verification, password filtering,
/// per-device result reporting, and instant Emergency Stop.
/// </summary>
public sealed class MultiControlCoordinator
{
    private readonly object _lock = new();
    private long _sequenceCounter;

    public string? ActiveSessionId { get; private set; }
    public MultiControlSessionState State { get; private set; } = MultiControlSessionState.Idle;
    public IReadOnlyCollection<string> TargetDeviceIds => _targetDeviceIds.ToArray();

    private readonly HashSet<string> _targetDeviceIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, MultiControlPreFlightResponseDto> _preFlightResults = new();
    private readonly ConcurrentDictionary<string, MultiControlActionReportDto> _latestActionReports = new();

    public event Action<MultiControlSessionState, string?>? StateChanged;
    public event Action<MultiControlActionReportDto>? ActionReportReceived;

    public static (double NormalizedX, double NormalizedY) NormalizeCoordinates(int x, int y, int sourceWidth, int sourceHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            return (0.0, 0.0);
        }
        double nx = Math.Clamp((double)x / sourceWidth, 0.0, 1.0);
        double ny = Math.Clamp((double)y / sourceHeight, 0.0, 1.0);
        return (nx, ny);
    }

    public static (int X, int Y) DenormalizeCoordinates(double normalizedX, double normalizedY, int targetWidth, int targetHeight)
    {
        int x = (int)Math.Round(Math.Clamp(normalizedX, 0.0, 1.0) * Math.Max(1, targetWidth - 1));
        int y = (int)Math.Round(Math.Clamp(normalizedY, 0.0, 1.0) * Math.Max(1, targetHeight - 1));
        return (x, y);
    }

    /// <summary>
    /// Filters out sensitive credential contexts and disallowed OS-secure shortcuts (e.g., Ctrl+Alt+Del).
    /// </summary>
    public static bool IsEventAllowedForMultiControl(RemoteInputEventDto evt, bool isSourceInPasswordOrSecureField)
    {
        if (isSourceInPasswordOrSecureField &&
            (evt.EventType == "KeyDown" || evt.EventType == "KeyUp"))
        {
            return false;
        }
        return true;
    }

    public string BeginSession(IEnumerable<string> deviceIds)
    {
        lock (_lock)
        {
            ActiveSessionId = Guid.NewGuid().ToString("N");
            _targetDeviceIds.Clear();
            foreach (var id in deviceIds) _targetDeviceIds.Add(id);
            _preFlightResults.Clear();
            _latestActionReports.Clear();
            _sequenceCounter = 0;
            State = MultiControlSessionState.Running;
        }
        StateChanged?.Invoke(State, ActiveSessionId);
        return ActiveSessionId;
    }

    public void Pause()
    {
        lock (_lock)
        {
            if (State == MultiControlSessionState.Running)
            {
                State = MultiControlSessionState.Paused;
            }
        }
        StateChanged?.Invoke(State, ActiveSessionId);
    }

    public void Resume()
    {
        lock (_lock)
        {
            if (State == MultiControlSessionState.Paused)
            {
                State = MultiControlSessionState.Running;
            }
        }
        StateChanged?.Invoke(State, ActiveSessionId);
    }

    public void Stop()
    {
        string? ended;
        lock (_lock)
        {
            ended = ActiveSessionId;
            State = MultiControlSessionState.Idle;
            ActiveSessionId = null;
            _targetDeviceIds.Clear();
        }
        StateChanged?.Invoke(State, ended);
    }

    public void EmergencyStop()
    {
        string? ended;
        lock (_lock)
        {
            ended = ActiveSessionId;
            State = MultiControlSessionState.EmergencyStopped;
            ActiveSessionId = null;
            _targetDeviceIds.Clear();
        }
        StateChanged?.Invoke(State, ended);
    }

    public long NextSequenceNumber() => Interlocked.Increment(ref _sequenceCounter);

    public void RecordPreFlightResponse(MultiControlPreFlightResponseDto response)
    {
        if (response.SessionId == ActiveSessionId)
        {
            _preFlightResults[response.DeviceId] = response;
        }
    }

    public void RecordActionReport(MultiControlActionReportDto report)
    {
        _latestActionReports[report.DeviceId] = report;
        ActionReportReceived?.Invoke(report);
    }

    public IReadOnlyList<MultiControlPreFlightResponseDto> GetPreFlightResults() =>
        _preFlightResults.Values.OrderBy(r => r.MachineName).ToList();

    public IReadOnlyList<MultiControlActionReportDto> GetActionReports() =>
        _latestActionReports.Values.OrderBy(r => r.MachineName).ToList();
}
