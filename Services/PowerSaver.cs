using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Dockhaven.Services;

/// <summary>
/// Battery saver: while it is active the dock drops what only looks nice and costs power (animations, magnifying,
/// moving effects, live glass). It is on when the user switched it on, or (auto) when the PC runs on battery or
/// Windows' own Battery Saver is on.
/// </summary>
internal static class PowerSaver
{
    private static DispatcherTimer? _timer;
    private static bool _setting, _auto, _onBattery, _last;

    /// <summary>The PC runs on battery (or Windows' own Battery Saver is on).</summary>
    public static bool OnBattery => _onBattery;

    public static bool Active => _setting || (_auto && _onBattery);

    /// <summary>The saver turned on or off.</summary>
    public static event Action? Changed;

    public static void Start(Dispatcher dispatcher)
    {
        if (_timer is not null) return;
        _onBattery = ReadOnBattery();
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(20) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        SystemEvents.PowerModeChanged += (_, _) => dispatcher.BeginInvoke(Refresh);
    }

    /// <summary>The user's choice: always on, and/or on battery.</summary>
    public static void Configure(bool on, bool auto)
    {
        _setting = on;
        _auto = auto;
        if (_timer is not null) _onBattery = ReadOnBattery();
        _last = Active; // the caller applies the new state itself
    }

    private static void Refresh()
    {
        _onBattery = ReadOnBattery();
        Notify();
    }

    private static void Notify()
    {
        var now = Active;
        if (now == _last) return;
        _last = now;
        Changed?.Invoke();
    }

    private static bool ReadOnBattery() =>
        GetSystemPowerStatus(out var status) && (status.AcLineStatus == 0 || status.SystemStatusFlag == 1);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out PowerStatus status);
}
