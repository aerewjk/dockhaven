using System.Management;
using System.Runtime.InteropServices;

namespace Dockhaven.Services;

internal static class MonitorBrightness
{
    internal sealed record Control(string Name, int Percent, string Display, int Index);
    private const string Laptop = "WMI";

    internal static List<Control> Read(Display[] displays)
    {
        var controls = new List<Control>();
        foreach (var display in displays)
            WithMonitors(display, (monitors) =>
            {
                for (var i = 0; i < monitors.Length; i++)
                    if (GetMonitorBrightness(monitors[i].Handle, out var min, out var current, out var max) && max > min)
                        controls.Add(new(monitors[i].Name, (int)Math.Clamp(100d * (current - (double)min) / (max - min), 0, 100), display.Key, i));
                return true;
            });
        try
        {
            using var query = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightness WHERE Active = TRUE");
            using var results = query.Get();
            foreach (ManagementObject monitor in results)
            {
                using (monitor)
                    if (monitor["InstanceName"] is string instance && monitor["CurrentBrightness"] is byte level)
                        controls.Add(new(((App)System.Windows.Application.Current).T("Built-in display", "الشاشة المدمجة"), level, Laptop + instance, -1));
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException) { }
        return controls;
    }

    internal static bool Set(Control control, int percent)
    {
        if (control.Index < 0)
        {
            try
            {
                using var query = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE");
                using var results = query.Get();
                foreach (ManagementObject monitor in results)
                {
                    using (monitor)
                        if (Laptop + monitor["InstanceName"] == control.Display)
                            return Convert.ToUInt32(monitor.InvokeMethod("WmiSetBrightness", [1u, (byte)percent])) == 0;
                }
            }
            catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException) { }
            return false;
        }
        var display = Displays.Read().FirstOrDefault(d => d.Key == control.Display);
        return display.Handle != 0 && WithMonitors(display, monitors =>
        {
            if (control.Index >= monitors.Length || monitors[control.Index].Name != control.Name) return false;
            var handle = monitors[control.Index].Handle;
            return GetMonitorBrightness(handle, out var min, out _, out var max) && max > min
                && SetMonitorBrightness(handle, min + (uint)Math.Round((max - min) * (percent / 100d)));
        });
    }

    private static bool WithMonitors(Display display, Func<PhysicalMonitor[], bool> action)
    {
        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(display.Handle, out var count) || count is 0 or > 32) return false;
        var monitors = new PhysicalMonitor[count];
        if (!GetPhysicalMonitorsFromHMONITOR(display.Handle, count, monitors)) return false;
        try { return action(monitors); }
        finally { DestroyPhysicalMonitors(count, monitors); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        internal nint Handle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Name;
    }

    [DllImport("dxva2.dll")] private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint monitor, out uint count);
    [DllImport("dxva2.dll")] private static extern bool GetPhysicalMonitorsFromHMONITOR(nint monitor, uint count, [Out] PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll")] private static extern bool DestroyPhysicalMonitors(uint count, [In] PhysicalMonitor[] monitors);
    [DllImport("dxva2.dll")] private static extern bool GetMonitorBrightness(nint monitor, out uint min, out uint current, out uint max);
    [DllImport("dxva2.dll")] private static extern bool SetMonitorBrightness(nint monitor, uint value);
}
