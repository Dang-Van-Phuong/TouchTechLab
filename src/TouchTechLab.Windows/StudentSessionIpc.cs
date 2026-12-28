using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace TouchTechLab.Windows;

public sealed record SessionIpcMessage(string Type, string PayloadJson);

/// <summary>
/// Named Pipe IPC bridge between TouchTechLab.Student.Service (Session 0)
/// and TouchTechLab.Student.Tray (interactive student session).
/// </summary>
public sealed class StudentSessionIpcServer : IAsyncDisposable
{
    public const string PipeName = "TouchTechLab_StudentSessionPipe";
    private readonly CancellationTokenSource _cts = new();
    private NamedPipeServerStream? _activePipe;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private Task? _listenTask;

    public event Action<SessionIpcMessage>? MessageFromTrayReceived;

    public void Start()
    {
        _listenTask = Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private static NamedPipeServerStream CreateAccessiblePipe()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            PipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 524288,
            outBufferSize: 524288,
            security);
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var pipe = CreateAccessiblePipe();
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                _activePipe = pipe;

                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                while (!ct.IsCancellationRequested && pipe.IsConnected)
                {
                    string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null) break;
                    var msg = JsonSerializer.Deserialize<SessionIpcMessage>(line);
                    if (msg is not null) MessageFromTrayReceived?.Invoke(msg);
                }

                _activePipe = null;
                await pipe.DisposeAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(500, ct).ConfigureAwait(false); }
        }
    }

    public async Task SendToTrayAsync<T>(string type, T payload)
    {
        var pipe = _activePipe;
        if (pipe is null || !pipe.IsConnected) return;

        string json = JsonSerializer.Serialize(new SessionIpcMessage(type, JsonSerializer.Serialize(payload))) + "\n";
        byte[] bytes = Encoding.UTF8.GetBytes(json);

        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (pipe.IsConnected)
            {
                await pipe.WriteAsync(bytes).ConfigureAwait(false);
                await pipe.FlushAsync().ConfigureAwait(false);
            }
        }
        catch { }
        finally { _writeLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_activePipe is not null) { try { await _activePipe.DisposeAsync().ConfigureAwait(false); } catch { } }
        if (_listenTask is not null) { try { await _listenTask.ConfigureAwait(false); } catch { } }
        _writeLock.Dispose();
        _cts.Dispose();
    }
}
