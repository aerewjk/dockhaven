using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Models;
using Dockhaven.Widgets;
using Windows.Media.Ocr;

namespace Dockhaven;

internal static partial class Checks
{
    private static async Task CheckUpgrades(App app, TextWriter log)
    {
        var entry = new StartMenuWindow.Entry("إِعْدَادَات ١٢٣", () => {});
        if (StartMenuWindow.Rank(entry, "اعدادات 123") != 0 || StartMenuWindow.Rank(entry, "إعْداد") != 1)
            throw new InvalidOperationException("Arabic search variant failed.");
        log.WriteLine("PASS Arabic Start search matched diacritics, alef variants and Arabic-Indic digits.");
        var note = new AppNotification(1,"test.whatsapp","Test chat","",DateTime.UtcNow,null,false,null,true);
        ReplyDrafts.Open(note);
        var editor = app.Windows.OfType<Window>().Single(w => w.Title.EndsWith("Test chat"));
        editor.UpdateLayout();
        var box = Find<System.Windows.Controls.TextBox>(editor)!;
        box.Text = "unsent test";
        editor.Close();
        var other = note with { Id = 2 };
        ReplyDrafts.Save(other, "second");
        if (ReplyDrafts.Saved.Count() != 2) throw new InvalidOperationException("Draft collision.");
        ReplyDrafts.Open(note);
        editor = app.Windows.OfType<Window>().Single(w => w.Title.EndsWith("Test chat"));
        editor.UpdateLayout();
        if (Find<System.Windows.Controls.TextBox>(editor)?.Text != "unsent test") throw new InvalidOperationException("Expired draft was lost.");
        editor.Close();
        ReplyDrafts.Save(note,"");
        ReplyDrafts.Save(other,"");
        log.WriteLine("PASS draft editor reopened the correct text after the alert disappeared; same-name alerts stayed separate.");

        using (var bar = new WidgetBar())
        {
            var keep = new[] { WidgetIds.Clock, WidgetIds.Calculator, WidgetIds.Internet, WidgetIds.Notifications };
            bar.Apply(new WidgetSettings(Hidden: WidgetIds.All.Except(keep).ToList()));
            var original = bar.Children.Cast<UIElement>().ToArray();
            bar.FitDock(55);
            if (bar.Children.Count != 2 || !bar.Children.Contains(original[^1])) throw new InvalidOperationException("More displaced the bell.");
            bar.FitDock(double.PositiveInfinity);
            if (!original.SequenceEqual(bar.Children.Cast<UIElement>())) throw new InvalidOperationException("Overflow restore lost tiles.");
        }
        log.WriteLine("PASS narrow layout kept notifications and More; wide layout restored the original controls and order.");

        var screen = new Display(8,"temporary-device",new Int32Rect(0,0,800,600),false,"stable-monitor-id");
        var primary = new Display(7,"primary",new Int32Rect(800,0,900,600),true,"primary-id");
        if (Displays.Select([primary,screen],screen.Key).Single() != screen || Displays.Select([primary],screen.Key).Single() != primary ||
            Displays.Select([primary,screen with { Id = "renumbered" }],screen.Key).Single().Handle != screen.Handle)
            throw new InvalidOperationException("Monitor reconnect identity failed.");
        log.WriteLine("PASS monitor selection retained identity through a simulated disconnect and Windows device renumbering.");
        var options = OcrEngine.AvailableRecognizerLanguages;
        log.WriteLine("Installed OCR languages: " + string.Join(", ", options.Select(l => l.LanguageTag)));
        foreach (var language in options.Where(l => l.LanguageTag.StartsWith("en") || l.LanguageTag.StartsWith("ar")))
        {
            var ar = language.LanguageTag.StartsWith("ar");
            var word = ar ? "مرحبا بكم في بغداد" : "Welcome to Baghdad";
            var visual = new System.Windows.Controls.TextBlock { Text = word, Background = Brushes.White, Foreground = Brushes.Black,
                Padding = new Thickness(16), FontFamily = new FontFamily("Arial"), FontSize = 48,
                FlowDirection = ar ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                Language = System.Windows.Markup.XmlLanguage.GetLanguage(language.LanguageTag) };
            visual.Measure(new Size(500,110));
            visual.Arrange(new Rect(0,0,500,110));
            visual.UpdateLayout();
            var image = new RenderTargetBitmap(500,110,96,96,PixelFormats.Pbgra32);
            image.Render(visual);
            var value = await ClipboardOcr.Read(image,language);
            if (!StartMenuWindow.SearchForm(value).Contains(word,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("OCR sample failed: " + language.LanguageTag + " -> " + value);
            log.WriteLine("PASS native OCR recognized sample in " + language.LanguageTag);
        }
    }

    private static void CheckWorkspace(App app, MainWindow dock, TextWriter log)
    {
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        try
        {
            foreach (var name in new[] { "Work test A", "Work test B" })
            {
                var path = Path.Combine(App.DataDirectory,name + ".lnk");
                dynamic link = ((dynamic)shell).CreateShortcut(path);
                try
                {
                    link.TargetPath = Path.Combine(Environment.SystemDirectory,"cmd.exe");
                    link.Arguments = "/d /c exit 23";
                    link.WindowStyle = 7;
                    link.Save();
                }
                finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link); }
                dock.PinWorkspace(path);
                if (!app.FeaturePreferences.Current.Shortcuts!.Any(s => s.Target == path)) throw new InvalidOperationException("Workspace pin lost shortcut identity.");
                using var opened = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden });
                if (opened is null || !opened.WaitForExit(4000) || opened.ExitCode != 23) throw new InvalidOperationException("Pinned workspace arguments failed.");
            }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        log.WriteLine("PASS two workspace shortcut pins sharing a launcher kept distinct identities and Windows executed their arguments.");
    }
}
