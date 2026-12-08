using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Dockhaven.Services;

internal static class FileUsers
{
    internal static string[] Read(string path)
    {
        var resources = Directory.Exists(path)
            ? Directory.EnumerateFiles(path, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint }).Take(1025).ToArray()
            : [path];
        if (resources.Length == 0) return [];
        if (resources.Length > 1024) throw new IOException("Select a file or a smaller folder (up to 1,024 files).");
        Require(RmStartSession(out var session, 0, new StringBuilder(33)));
        try
        {
            Require(RmRegisterResources(session, (uint)resources.Length, resources, 0, 0, 0, 0));
            uint count = 0;
            uint reasons = 0;
            ProcessInfo[]? processes = null;
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var result = RmGetList(session, out var needed, ref count, processes, ref reasons);
                if (result == 0) return processes?.Take((int)count).Select(p => p.Name + " (PID " + p.Pid + ")").Distinct().ToArray() ?? [];
                if (result != 234) Require(result);
                count = needed;
                processes = new ProcessInfo[count];
            }
            throw new Win32Exception(234);
        }
        finally { RmEndSession(session); }
    }

    private static void Require(int result) { if (result != 0) throw new Win32Exception(result); }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessInfo
    {
        internal uint Pid;
        internal System.Runtime.InteropServices.ComTypes.FILETIME Started;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string Service;
        internal uint Type, Status, Session;
        [MarshalAs(UnmanagedType.Bool)] internal bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint fileCount, string[] files, uint appCount, nint apps, uint serviceCount, nint services);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [Out] ProcessInfo[]? processes, ref uint reasons);
    [DllImport("rstrtmgr.dll")] private static extern int RmEndSession(uint session);
}
