using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Threading.Channels;
using TouchTechLab.Core.Models;
using TouchTechLab.Protocol;

namespace TouchTechLab.Server;

public sealed class ConnectedStudentClient : IAsyncDisposable
{
    private readonly TcpClient _tcpClient;
    private readonly SslStream _sslStream;
    private readonly Channel<ProtocolFrame> _outboundChannel;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<CommandAckDto>> _pendingAcks = new();
    private readonly Task _writerTask;

    public string DeviceId { get; }
    public string LabId { get; set; }
    public string MachineName { get; set; }
    public string RemoteIp { get; }
    public DateTime ConnectedAtUtc { get; } = DateTime.UtcNow;
    public DateTime LastSeenAtUtc { get; set; } = DateTime.UtcNow;
    public double LastRttMs { get; set; } = 5.0;
    public MachineTelemetry? LatestTelemetry { get; set; }
    public ScreenFramePacketDto? LatestThumbnail { get; set; }
    public IReadOnlyList<RunningProcessInfo> LatestProcesses { get; set; } = Array.Empty<RunningProcessInfo>();
    public IReadOnlyList<InstalledSoftwareInfo> LatestInstalledSoftware { get; set; } = Array.Empty<InstalledSoftwareInfo>();
    public bool IsConnected => !_cts.IsCancellationRequested && _tcpClient.Connected;

    public ConnectedStudentClient(
        string deviceId,
        string labId,
        string machineName,
        string remoteIp,
        TcpClient tcpClient,
        SslStream sslStream,
        int outboundCapacity)
    {
        DeviceId = deviceId;
        LabId = labId;
        MachineName = machineName;
        RemoteIp = remoteIp;
        _tcpClient = tcpClient;
        _sslStream = sslStream;
        _outboundChannel = Channel.CreateBounded<ProtocolFrame>(new BoundedChannelOptions(outboundCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _writerTask = Task.Run(RunWriterLoopAsync);
    }

    public Stream Stream => _sslStream;
    public CancellationToken CancellationToken => _cts.Token;

    public bool TryEnqueue(ProtocolFrame frame)
    {
        return !_cts.IsCancellationRequested && _outboundChannel.Writer.TryWrite(frame);
    }

    public async Task<CommandAckDto> SendCommandAndWaitAckAsync(ProtocolFrame frame, TimeSpan timeout, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<CommandAckDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingAcks[frame.CorrelationId] = tcs;

        if (!TryEnqueue(frame))
        {
            _pendingAcks.TryRemove(frame.CorrelationId, out _);
            return new CommandAckDto(frame.CorrelationId, DeviceId, false, "Không thể xếp hàng lệnh (máy đã ngắt kết nối).");
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        linkedCts.CancelAfter(timeout);

        try
        {
            return await tcs.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new CommandAckDto(frame.CorrelationId, DeviceId, false, "Hết thời gian chờ phản hồi từ máy học sinh.");
        }
        finally
        {
            _pendingAcks.TryRemove(frame.CorrelationId, out _);
        }
    }

    public void CompleteAck(CommandAckDto ack)
    {
        if (_pendingAcks.TryRemove(ack.CorrelationId, out var tcs))
        {
            tcs.TrySetResult(ack);
        }
    }

    private async Task RunWriterLoopAsync()
    {
        try
        {
            await foreach (var frame in _outboundChannel.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                await ProtocolFrame.WriteAsync(_sslStream, frame, _cts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Connection closed or aborted
        }
        finally
        {
            CancelAllPendingAcks();
        }
    }

    private void CancelAllPendingAcks()
    {
        foreach (var kv in _pendingAcks)
        {
            if (_pendingAcks.TryRemove(kv.Key, out var tcs))
            {
                tcs.TrySetResult(new CommandAckDto(kv.Key, DeviceId, false, "Kết nối tới máy học sinh đã bị ngắt."));
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_cts.IsCancellationRequested)
        {
            _cts.Cancel();
        }
        _outboundChannel.Writer.TryComplete();
        CancelAllPendingAcks();
        try { _sslStream.Dispose(); } catch { }
        try { _tcpClient.Dispose(); } catch { }
        try { await _writerTask.ConfigureAwait(false); } catch { }
        _cts.Dispose();
    }
}
