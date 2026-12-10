using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;

namespace Dockhaven.Services;

internal static class UsbStorage
{
    internal sealed record Drive(string Label, string InstanceId);

    private static readonly object Gate = new();
    private static Task<ManagementEventWatcher?>? _watcherStart;
    private static Dispatcher? _dispatcher;

    /// <summary>Removable USB drives connected right now; kept current on plug, unplug and eject.</summary>
    internal static int Count { get; private set; }

    /// <summary>Raised on the UI thread when <see cref="Count"/> changes.</summary>
    internal static event EventHandler? CountChanged;

    /// <summary>The eject tile shows only while a drive is connected, and never when the user turned it off.</summary>
    internal static bool ShowEject(bool enabled, int count) => enabled && count > 0;

    /// <summary>Listens for volumes arriving and leaving (Windows pushes these; nothing polls).</summary>
    internal static void StartWatching(Dispatcher dispatcher)
    {
        if (_watcherStart is not null) return;
        _dispatcher = dispatcher;
        // WMI registration can block before the dock handles its first input.
        _watcherStart = Task.Run(() =>
        {
            ManagementEventWatcher? watcher = null;
            try
            {
                watcher = new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_VolumeChangeEvent WHERE EventType = 2 OR EventType = 3"));
                watcher.EventArrived += (_, _) =>
                {
                    Refresh();
                    // The disk can outlive its volume by a moment after an unplug; look once more.
                    _ = Task.Delay(1000).ContinueWith(_ => Refresh(), TaskScheduler.Default);
                };
                watcher.Start();
            }
            catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
            {
                AppLog.Write($"USB storage watcher: {ex.Message}");
            }
            Refresh();
            return watcher;
        });
    }

    internal static void StopWatching()
    {
        _dispatcher = null;
        var start = _watcherStart;
        _watcherStart = null;
        if (start is null) return;
        _ = start.ContinueWith(completed =>
        {
            using var watcher = completed.Result;
            try { watcher?.Stop(); }
            catch (Exception ex) when (ex is ManagementException or COMException) { }
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>Counts the drives again in the background and tells the UI if the number changed.</summary>
    internal static void Refresh() => Task.Run(() =>
    {
        // One count at a time, posted in order, so a slow older count never overwrites a newer one.
        lock (Gate)
        {
            var dispatcher = _dispatcher;
            if (dispatcher is null) return;
            int count;
            try { count = Read().Count; }
            catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
            {
                AppLog.Write($"USB storage count: {ex.Message}");
                return;
            }
            dispatcher.BeginInvoke(() =>
            {
                if (dispatcher != _dispatcher || count == Count) return;
                Count = count;
                CountChanged?.Invoke(null, EventArgs.Empty);
            });
        }
    });

    internal static IReadOnlyList<Drive> Read()
    {
        var usb = Query(@"root\Microsoft\Windows\Storage",
            "SELECT Number, FriendlyName FROM MSFT_Disk WHERE BusType = 7 AND IsBoot = FALSE AND IsSystem = FALSE",
            item => (Number: Convert.ToUInt32(item["Number"]), Name: Convert.ToString(item["FriendlyName"]) ?? "USB"));
        var names = usb.ToDictionary(disk => disk.Number, disk => disk.Name);
        if (names.Count == 0) return [];
        return Query(@"root\CIMV2", "SELECT Index, PNPDeviceID FROM Win32_DiskDrive",
                item => (Number: Convert.ToUInt32(item["Index"]), Id: Convert.ToString(item["PNPDeviceID"])))
            .Where(disk => names.ContainsKey(disk.Number) && disk.Id is not null && RemovableNode(disk.Id) != 0)
            .Select(disk => new Drive($"{names[disk.Number]} (#{disk.Number})", disk.Id!))
            .ToArray();
    }

    internal static bool Eject(Drive drive)
    {
        var node = RemovableNode(drive.InstanceId);
        return node != 0 && CM_Request_Device_EjectW(node, out _, new StringBuilder(260), 260, 0) == 0;
    }

    private static uint RemovableNode(string id)
    {
        if (CM_Locate_DevNodeW(out var node, id, 0) != 0) return 0;
        var nodeId = new StringBuilder(260);
        do
        {
            if (CM_Get_Device_IDW(node, nodeId, (uint)nodeId.Capacity, 0) != 0) return 0;
            var instance = nodeId.ToString();
            if (instance.StartsWith("USB\\ROOT_HUB", StringComparison.OrdinalIgnoreCase)) return 0;

            uint length = sizeof(uint);
            const uint capabilitiesProperty = 0x10;
            const uint removable = 4;
            if (CM_Get_DevNode_Registry_PropertyW(node, capabilitiesProperty, out _, out var capabilities, ref length, 0) == 0
                && (capabilities & removable) != 0)
                return node;

            // Stop at the USB device so an eject can never target its upstream hub.
            if (instance.StartsWith("USB\\VID_", StringComparison.OrdinalIgnoreCase)) return 0;
        } while (CM_Get_Parent(out node, node, 0) == 0);
        return 0;
    }

    private static List<T> Query<T>(string scope, string query, Func<ManagementBaseObject, T> read)
    {
        using var search = new ManagementObjectSearcher(scope, query);
        using var items = search.Get();
        var result = new List<T>();
        foreach (var item in items)
        {
            using (item) result.Add(read(item));
        }
        return result;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")]
    private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_IDW(uint node, StringBuilder id, uint length, uint flags);
    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_Registry_PropertyW(uint node, uint property, out uint type, out uint value,
        ref uint length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Request_Device_EjectW(uint node, out uint veto, StringBuilder vetoName, uint length, uint flags);
}
