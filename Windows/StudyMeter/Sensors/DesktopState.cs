using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace StudyMeter;

// These are per-session notifications only. No keyboard/mouse interception.
internal sealed class DesktopState : IDisposable
{
    readonly Window window;
    readonly Action changed;
    HwndSource? source;
    nint handle, power;
    bool registered;
    internal DesktopPause Pause { get; } = new();
    internal bool Accessible => !Pause.Suspended && DesktopForeground.OnUserDesktop();

    public DesktopState(Window window, Action changed)
    {
        this.window = window;
        this.changed = changed;
        window.SourceInitialized += Initialize;
        if (new WindowInteropHelper(window).Handle != 0) Initialize(window, EventArgs.Empty);
    }

    void Initialize(object? sender, EventArgs e)
    {
        if (source != null) return;
        handle = new WindowInteropHelper(window).Handle;
        source = HwndSource.FromHwnd(handle);
        if (source is null) return;
        source.AddHook(WindowMessage);
        registered = WTSRegisterSessionNotification(handle, 0);
        var id = SessionDisplay;
        power = RegisterPowerSettingNotification(handle, ref id, 0);
    }

    // GUID_SESSION_DISPLAY_STATUS is specific to the local/RDP session.
    static readonly Guid SessionDisplay = new("2b84c20e-ad23-4ddf-93db-05ffbd7efca5");

    nint WindowMessage(nint hwnd, int message, nint code, nint data, ref bool handled)
    {
        const int SessionChanged = 0x02b1, PowerBroadcast = 0x218, PowerSettingChange = 0x8013;
        bool was = Pause.Suspended;
        if (message == SessionChanged) Pause.Session((int)code);
        if (message == PowerBroadcast)
        {
            if (code == PowerSettingChange && data != 0 &&
                Marshal.PtrToStructure<Guid>(data) == SessionDisplay && Marshal.ReadInt32(data, 16) >= 4)
                Pause.Display(Marshal.ReadInt32(data, 20));
            else Pause.Power((int)code);
        }
        if (was != Pause.Suspended) changed();
        return 0;
    }

    public void Dispose()
    {
        window.SourceInitialized -= Initialize;
        if (power != 0) UnregisterPowerSettingNotification(power);
        if (registered) WTSUnRegisterSessionNotification(handle);
        if (source is { IsDisposed: false }) source.RemoveHook(WindowMessage);
        source = null;
        power = 0;
        registered = false;
    }

    [DllImport("wtsapi32")] static extern bool WTSRegisterSessionNotification(nint handle, uint flags);
    [DllImport("wtsapi32")] static extern bool WTSUnRegisterSessionNotification(nint handle);
    [DllImport("user32")] static extern nint RegisterPowerSettingNotification(nint handle, ref Guid setting, uint flags);
    [DllImport("user32")] static extern bool UnregisterPowerSettingNotification(nint registration);
}

internal sealed class DesktopPause
{
    volatile bool locked, asleep, displayOff, disconnected;
    public bool Suspended => locked || asleep || displayOff || disconnected;
    public void Session(int code)
    {
        switch (code)
        {
            case 1: case 3: case 5: disconnected = false; break;
            case 2: case 4: case 6: disconnected = true; break;
            case 7: locked = true; break;
            case 8: locked = false; break;
        }
    }
    public void Display(int state) => displayOff = state == 0;
    public void Power(int code)
    {
        if (code == 4) asleep = true;
        if (code is 6 or 7 or 18) asleep = false;
    }
}

internal readonly record struct DesktopForeground(nint Window, uint Pid)
{
    public static DesktopForeground Current
    {
        get
        {
            nint handle = GetForegroundWindow();
            if (handle == 0 || !IsWindowVisible(handle) || IsIconic(handle)) return default;
            GetWindowThreadProcessId(handle, out uint pid);
            return pid == 0 || pid == Environment.ProcessId ? default : new(handle, pid);
        }
    }
    public bool IsCurrent => Pid != 0 && this == Current && OnUserDesktop();

    public string AppId()
    {
        try
        {
            using var process = Process.GetProcessById((int)Pid);
            return process.ProcessName.ToLowerInvariant();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return "";
        }
    }

    public static double IdleSeconds()
    {
        var info = new Input { Size = (uint)Marshal.SizeOf<Input>() };
        if (!GetLastInputInfo(ref info)) return double.PositiveInfinity;
        // Both values use the same wrapping 32-bit uptime clock. A small
        // backward input timestamp is explicitly allowed by GetLastInputInfo.
        uint now = unchecked((uint)Environment.TickCount64);
        return IdleFor(now, info.Last);
    }

    internal static double IdleFor(uint now, uint last) => unchecked(now - last) / 1000d;

    public static bool OnUserDesktop()
    {
        // Fail closed on the secure desktop, a screen saver and failed checks.
        const uint ReadObjects = 1;
        const int ObjectName = 2;
        nint current = OpenInputDesktop(0, false, ReadObjects);
        if (current == 0) return false;
        try
        {
            var label = new StringBuilder(80);
            return GetUserObjectInformationW(current, ObjectName, label, label.Capacity * 2, out _)
                && string.Equals(label.ToString(), "Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(current); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Size, Last; }
    [DllImport("user32")] static extern bool GetLastInputInfo(ref Input value);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32")] static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32")] static extern bool CloseDesktop(nint desktop);
    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern bool GetUserObjectInformationW(nint desktop, int index, StringBuilder value, int bytes, out int needed);
}
