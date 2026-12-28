using System.Runtime.Versioning;
using TouchTechLab.Core.Interfaces;
using TouchTechLab.Core.Models;
using TouchTechLab.Protocol;
using TouchTechLab.Windows;

namespace TouchTechLab.Student.Service;

/// <summary>
/// Bridges Session 1 screen frames captured by TouchTechLab.Student.Tray into Session 0 StudentAgent.
/// Solves Windows Session 0 Isolation where CopyFromScreen cannot see the student's interactive desktop.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TrayBridgedScreenCapturer : IScreenCapturer
{
    private readonly WindowsScreenCapturer _fallback = new();
    private volatile CapturedFrame? _latestTrayFrame;
    private long _sequence;

    public void UpdateFrameFromTray(int displayIndex, int srcW, int srcH, int encW, int encH, byte[] jpegBytes)
    {
        if (jpegBytes.Length == 0) return;
        _latestTrayFrame = new CapturedFrame(
            displayIndex,
            srcW,
            srcH,
            encW,
            encH,
            jpegBytes,
            "jpeg",
            Interlocked.Increment(ref _sequence),
            DateTime.UtcNow);
    }

    public IReadOnlyList<DisplayInfo> GetDisplays()
    {
        var frame = _latestTrayFrame;
        if (frame is not null)
        {
            return new[] { new DisplayInfo(frame.DisplayIndex, frame.SourceWidth, frame.SourceHeight, true) };
        }
        return _fallback.GetDisplays();
    }

    public CapturedFrame CaptureDisplay(int displayIndex, int maxWidth, int maxHeight, int jpegQuality)
    {
        var frame = _latestTrayFrame;
        if (frame is not null && (DateTime.UtcNow - frame.CapturedAtUtc).TotalSeconds < 10)
        {
            return frame;
        }
        return _fallback.CaptureDisplay(displayIndex, maxWidth, maxHeight, jpegQuality);
    }
}

/// <summary>
/// Forwards Remote Control / Multi-Control mouse & keyboard events from Session 0 Student.Service
/// into Session 1 Student.Tray so SendInput executes on the student's real interactive desktop.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TrayBridgedInputInjector : IInputInjector
{
    private readonly StudentSessionIpcServer _ipcServer;
    private readonly WindowsInputInjector _fallback = new();

    public TrayBridgedInputInjector(StudentSessionIpcServer ipcServer)
    {
        _ipcServer = ipcServer;
    }

    public bool IsFocusedControlSensitivePasswordField() => _fallback.IsFocusedControlSensitivePasswordField();

    public void MoveMouseNormalized(double normalizedX, double normalizedY, int displayIndex = 0)
    {
        _ = _ipcServer.SendToTrayAsync("RemoteInput", new RemoteInputEventDto("MouseMove", normalizedX, normalizedY, displayIndex, null, 0, 0, false, false, null));
        try { _fallback.MoveMouseNormalized(normalizedX, normalizedY, displayIndex); } catch { }
    }

    public void MouseButton(string button, bool isDown, double normalizedX, double normalizedY, int displayIndex = 0)
    {
        _ = _ipcServer.SendToTrayAsync("RemoteInput", new RemoteInputEventDto(isDown ? "MouseDown" : "MouseUp", normalizedX, normalizedY, displayIndex, button, 0, 0, false, false, null));
        try { _fallback.MouseButton(button, isDown, normalizedX, normalizedY, displayIndex); } catch { }
    }

    public void MouseWheel(int delta, double normalizedX, double normalizedY, int displayIndex = 0)
    {
        _ = _ipcServer.SendToTrayAsync("RemoteInput", new RemoteInputEventDto("MouseWheel", normalizedX, normalizedY, displayIndex, null, delta, 0, false, false, null));
        try { _fallback.MouseWheel(delta, normalizedX, normalizedY, displayIndex); } catch { }
    }

    public void KeyEvent(int virtualKeyCode, bool isDown, bool isExtended = false)
    {
        _ = _ipcServer.SendToTrayAsync("RemoteInput", new RemoteInputEventDto(isDown ? "KeyDown" : "KeyUp", 0, 0, 0, null, 0, virtualKeyCode, isExtended, false, null));
        try { _fallback.KeyEvent(virtualKeyCode, isDown, isExtended); } catch { }
    }
}
