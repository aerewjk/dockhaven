using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Text;
using System.Globalization;

internal static class Recovery
{
    static bool Arabic
    {
        get
        {
            var path = Path.Combine(DataDir, "settings.json");
            if (File.Exists(path) && System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(path), "\\\"Arabic\\\"\\s*:\\s*true", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return true;
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        }
    }
    static string T(string english, string arabic) { return Arabic ? arabic : english; }
    static string DataDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dockhaven"); } }
    [STAThread] static int Main(string[] args)
    {
        try
        {
            if (args.Length == 1 && args[0] == "--check") { SelfCheck(); return 0; }
            if (args.Length == 1 && args[0] == "--restore-taskbar") // used by the uninstaller: no window
            {
                if (AnotherCopyIsRunning()) return 0;
                using (var guard = StopDock()) RestoreTaskbar();
                return 0;
            }
            var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dockhaven.exe");
            var old = exe + ".old";
            using (var dialog = new Form { Text = "Dockhaven Recovery", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                StartPosition = FormStartPosition.CenterScreen, RightToLeft = Arabic ? RightToLeft.Yes : RightToLeft.No, RightToLeftLayout = Arabic })
            using (var panel = new FlowLayoutPanel { AutoSize = true, Padding = new Padding(12), FlowDirection = FlowDirection.TopDown })
            {
                dialog.Controls.Add(panel);
                var restore = new Button { Text = T("Close Dockhaven and restore Windows taskbar", "إغلاق الشريط واستعادة شريط مهام ويندوز"), AutoSize = true, DialogResult = DialogResult.OK };
                var rollback = new Button { Text = T("Restore previous Dockhaven version", "استعادة الإصدار السابق"), AutoSize = true, Enabled = File.Exists(old), DialogResult = DialogResult.Retry };
                panel.Controls.Add(restore);
                panel.Controls.Add(rollback);
                var choice = dialog.ShowDialog();
                if (choice != DialogResult.OK && choice != DialogResult.Retry) return 0;
                if (choice == DialogResult.Retry && FileVersionInfo.GetVersionInfo(old).ProductName != "Dockhaven")
                    throw new InvalidDataException(T("The backup is not a Dockhaven executable.", "ملف النسخة الاحتياطية غير صالح."));
                using (var guard = StopDock())
                {
                    RestoreTaskbar();
                    if (choice == DialogResult.Retry) Swap(exe, old);
                }
                if (choice == DialogResult.Retry) Process.Start(exe);
            }
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length == 0) MessageBox.Show(error.Message, "Dockhaven Recovery", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    static bool AnotherCopyIsRunning()
    {
        var installed = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dockhaven.exe");
        int session;
        using (var current = Process.GetCurrentProcess()) session = current.SessionId;
        var other = false;
        foreach (var process in Process.GetProcessesByName("Dockhaven"))
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == session)
                        other |= !string.Equals(process.MainModule.FileName, installed, StringComparison.OrdinalIgnoreCase);
                }
                catch (System.ComponentModel.Win32Exception) { other = true; }
                catch (InvalidOperationException) { } // the process exited
            }
        }
        return other;
    }

    static Mutex StopDock()
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            bool created;
            var guard = new Mutex(false, @"Local\Dockhaven", out created);
            if (created) return guard;
            guard.Dispose();
            if (attempt == 0)
                try { using (var stop = EventWaitHandle.OpenExisting(@"Local\Dockhaven.Recovery.Exit")) stop.Set(); }
                catch (WaitHandleCannotBeOpenedException) { break; }
            Thread.Sleep(100);
        }
        throw new InvalidOperationException(T("Exit the running Dockhaven from its menu, then retry recovery.", "أغلق الشريط من قائمته ثم أعد محاولة الاستعادة."));
    }

    static void Swap(string exe, string old)
    {
        if (File.Exists(exe)) File.Replace(old, exe, exe + ".replaced");
        else File.Move(old, exe);
    }

    [StructLayout(LayoutKind.Sequential)] struct Bar { public uint size; public IntPtr hwnd; public uint message, edge; public int l,t,r,b; public IntPtr param; }
    delegate bool Callback(IntPtr hwnd, IntPtr arg);
    [DllImport("user32")] static extern bool EnumWindows(Callback cb, IntPtr arg);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int size);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] static extern bool ShowWindow(IntPtr hwnd,int mode);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("shell32")] static extern UIntPtr SHAppBarMessage(uint msg, ref Bar data);

    static bool ExplorerBars(bool show)
    {
        bool primary = false;
        EnumWindows(delegate(IntPtr hwnd, IntPtr arg) {
            var name = new StringBuilder(80);
            GetClassName(hwnd,name,name.Capacity);
            string cls = name.ToString();
            if (cls != "Shell_TrayWnd" && cls != "Shell_SecondaryTrayWnd") return true;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            try { using (var p = Process.GetProcessById((int)pid)) if (!p.ProcessName.Equals("explorer",StringComparison.OrdinalIgnoreCase)) return true; }
            catch (ArgumentException) { return true; }
            if (show) ShowWindow(hwnd, 4);
            if (cls == "Shell_TrayWnd" && (!show || IsWindowVisible(hwnd))) primary = true;
            return true;
        }, IntPtr.Zero);
        return primary;
    }

    static void RestoreTaskbar()
    {
        var journal = Path.Combine(DataDir, "taskbar-state.txt");
        if (!ExplorerBars(true)) throw new InvalidOperationException(T("Windows Explorer taskbar was unavailable.", "تعذّر الوصول إلى شريط مهام ويندوز."));
        if (!File.Exists(journal)) return;
        uint state;
        if (!uint.TryParse(File.ReadAllText(journal).Trim(), out state) || state > 3) throw new InvalidDataException(T("The saved taskbar state is invalid.", "حالة شريط المهام المحفوظة غير صالحة."));
        var data = new Bar { size = (uint)Marshal.SizeOf(typeof(Bar)), param = new IntPtr(state) };
        SHAppBarMessage(10, ref data);
        if ((SHAppBarMessage(4, ref data).ToUInt64() & 3) != state) throw new IOException(T("Windows could not restore the saved taskbar settings.", "تعذّرت استعادة إعدادات شريط المهام."));
        File.Delete(journal);
    }

    static void SelfCheck()
    {
        string dir = Path.Combine(Path.GetTempPath(), "Dockhaven-rollback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string exe = Path.Combine(dir, "test.exe"), old = exe + ".old";
        try
        {
            File.WriteAllText(exe,"new");
            File.WriteAllText(old,"previous");
            Swap(exe, old);
            if (File.ReadAllText(exe) != "previous" || File.ReadAllText(exe + ".replaced") != "new" || File.Exists(old) || !ExplorerBars(false)) throw new IOException();
        }
        finally { File.Delete(exe); File.Delete(old); File.Delete(exe + ".replaced"); Directory.Delete(dir); }
    }
}
