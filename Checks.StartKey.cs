using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Dockhaven.Services;
using static Dockhaven.Services.WindowsStartKey;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckWindowsStartKey(App app, TextWriter log)
    {
        app.Docks[0].Activate();
        using var binding = app.BindStartKey();
        foreach (var key in new[] { Left, Right })
        {
            Press(Key(key, Extended, test: true), Key(key, Extended | KeyUp, test: true));
            for (var i = 0; i < 20 && !app.Windows.OfType<StartMenuWindow>().Any(); i++) await Task.Delay(50);
            var menu = app.Windows.OfType<StartMenuWindow>().Single();
            if (StartKeyForeground() != Displays.Handle(menu))
                throw new InvalidOperationException("Dockhaven Start did not receive focus after the Windows key.");
            Press(Key(key, Extended, test: true), Key(key, Extended | KeyUp, test: true));
            for (var i = 0; i < 20 && menu.IsVisible; i++) await Task.Delay(50);
            if (menu.IsVisible) throw new InvalidOperationException("A second Windows key tap did not close Dockhaven Start.");
        }
        Press(Key(Left, Extended, test: true), Key(0x52, test: true),
              Key(0x52, KeyUp, test: true), Key(Left, Extended | KeyUp, test: true));
        var name = new StringBuilder(64);
        for (var i = 0; i < 20; i++)
        {
            GetClassNameW(StartKeyForeground(), name, name.Capacity);
            if (name.ToString() == "#32770") break;
            await Task.Delay(50);
        }
        if (name.ToString() != "#32770" || app.Windows.OfType<StartMenuWindow>().Any())
            throw new InvalidOperationException("Win+R did not open the Windows Run dialog.");
        Press(Key(0x1B, test: true), Key(0x1B, KeyUp, test: true));
        log.WriteLine("PASS Left and right Windows keys opened and closed Dockhaven Start; Win+R still opened the Windows Run dialog.");

        static void Press(params Input[] keys)
        {
            if (Send(keys) != keys.Length) throw new InvalidOperationException("Could not send Windows key test input.");
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern nint StartKeyForeground();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(nint window, StringBuilder name, int size);
}
