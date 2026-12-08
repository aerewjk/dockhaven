using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace Dockhaven.Services;

internal static class UsbStorage
{
    internal sealed record Drive(string Label, string InstanceId);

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
