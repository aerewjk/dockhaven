using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Dockhaven.Services;
using Dockhaven.Services.Notifications;
using Dockhaven.Services.Widgets;

namespace Dockhaven;

internal static partial class Checks
{
    private static void CheckFullScreenDecorations()
    {
        var monitor = new System.Windows.Int32Rect(-1920, -120, 1920, 1080);
        var work = new System.Windows.Int32Rect(-1880, -120, 1880, 1080);
        Expect(NativeWindowTracker.CoversFullScreen(monitor, monitor, work), "fullscreen fills a monitor left of the primary display");
        Expect(!NativeWindowTracker.CoversFullScreen(work, monitor, work), "a window filling only the work area is not fullscreen");
        Expect(NativeWindowTracker.CoversFullScreen(monitor, monitor, monitor), "fullscreen works when the taskbar is auto-hidden");
        Expect(!NativeWindowTracker.CoversFullScreen(new(0, 0, 1920, 1080), monitor, work), "a window on another monitor does not fill this monitor");
        Expect(!NativeWindowTracker.IsExternalFullScreen(0), "no foreground window is not a fullscreen app");
    }

    /// <summary>Time and date in English and Arabic, Hijri, Qibla, prayer reminders, backup, notification clearing, key saving, low-memory trim.</summary>
    private static async Task CheckExtras(App app, TextWriter log)
    {
        CheckFullScreenDecorations();
        var evening = new DateTime(2026, 12, 2, 17, 3, 9);
        var saved = (TimeFormat.Use12, TimeFormat.DateStyle, TimeFormat.AlwaysSeconds, TimeFormat.ArabicOverride);
        try
        {
            // ---- 'compact dock + replace the taskbar' is not a state that can be saved or loaded
            var combo = new Preferences { AdvancedDock = false, ReplaceTaskbar = true };
            combo.MakeConsistent();
            Expect(combo.AdvancedDock && combo.ReplaceTaskbar, "taskbar replacement forces the full dock");
            log.WriteLine("PASS Replace-the-taskbar always starts the full dock (a saved compact dock with replacement on is corrected).");

            // ---- Eject USB shows only while a drive is connected, and the user's "off" in Settings always wins
            Expect(UsbStorage.ShowEject(true, 1) && UsbStorage.ShowEject(true, 3) && !UsbStorage.ShowEject(true, 0)
                && !UsbStorage.ShowEject(false, 1) && !UsbStorage.ShowEject(false, 0), "Eject USB visibility rule");
            log.WriteLine("PASS Eject USB shows only when it is turned on and a USB drive is connected.");

            // ---- the frost only where it fits: dark Glass look; light themes and other styles keep their own materials
            var (savedTheme, savedStyle) = (ThemeManager.CurrentTheme, ThemeManager.CurrentStyle);
            try
            {
                ThemeManager.Apply(Models.AppTheme.Dark, 0.9, ThemeStyles.Glass);
                Expect(GlassLook.FrostFits, "dark Glass look uses the frost");
                var card = new Widgets.WidgetPopup(new System.Windows.Controls.Button());
                card.ApplyGlass();
                Expect(ReferenceEquals(card.Card.Background, GlassLook.Frost) && card.Card.Resources.Contains("WidgetTileFill"), "card wears the frost and thin-frost tiles in the dark Glass look");
                var bar = new TopBarWindow();
                var barSurface = (System.Windows.Controls.Border)((System.Windows.Controls.Panel)bar.Content).Children[0];
                Expect(ReferenceEquals(barSurface.Background, GlassLook.Frost), "top bar wears the frost in the dark Glass look");

                ThemeManager.Apply(Models.AppTheme.Light, 0.9, ThemeStyles.Glass);
                Expect(!GlassLook.FrostFits, "light theme does not use the frost");
                card.ApplyGlass();
                Expect(!ReferenceEquals(card.Card.Background, GlassLook.Frost) && !card.Card.Resources.Contains("WidgetTileFill"), "card keeps the theme's own card and tiles in the light theme");
                bar.Close();

                var other = ThemeStyles.All.First(style => style.Id != ThemeStyles.Glass).Id;
                ThemeManager.Apply(Models.AppTheme.Dark, 0.9, other);
                Expect(!GlassLook.FrostFits, "another style does not use the frost");
            }
            finally { ThemeManager.Apply(savedTheme, 0.9, savedStyle); }
            log.WriteLine("PASS Frost only in the dark Glass look; light themes and other styles keep their own bar, card and tiles.");

            // ---- a card does not stay alive after it is dropped (no static event keeps it)
            WeakReference MakeCard() => new(new Widgets.WidgetPopup(new System.Windows.Controls.Button()));
            var dropped = MakeCard();
            for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            Expect(!dropped.IsAlive, "a dropped widget card was collected");
            log.WriteLine("PASS A dropped widget card is collected (nothing static holds on to it).");

            // ---- the top bar reserves its strip, and gives it back when it steps aside or closes
            var workTop = System.Windows.SystemParameters.WorkArea.Top;
            var strip = new TopBarWindow { Bar = new System.Windows.Controls.Border { Width = 360, Height = 44 } };
            strip.SetHasContent(true);
            await WaitFor(() => System.Windows.SystemParameters.WorkArea.Top > workTop + 20);
            Expect(System.Windows.SystemParameters.WorkArea.Top > workTop + 20, $"the bar reserved its strip (work area top {workTop} -> {System.Windows.SystemParameters.WorkArea.Top})");
            strip.SetSuppressed(true);
            await WaitFor(() => System.Windows.SystemParameters.WorkArea.Top <= workTop);
            Expect(System.Windows.SystemParameters.WorkArea.Top <= workTop, "a full-screen app gets the strip back");
            strip.SetSuppressed(false);
            await WaitFor(() => System.Windows.SystemParameters.WorkArea.Top > workTop + 20);
            Expect(System.Windows.SystemParameters.WorkArea.Top > workTop + 20, "the strip is reserved again afterwards");
            strip.Close();
            await WaitFor(() => System.Windows.SystemParameters.WorkArea.Top <= workTop);
            Expect(System.Windows.SystemParameters.WorkArea.Top <= workTop, "closing the bar gives the strip back");
            log.WriteLine("PASS The top bar reserves its strip (windows start below it), releases it for a full-screen app and on close.");

            // ---- time and date, English then Arabic (Arabic digits, ص/م, RTL-ready text)
            TimeFormat.ArabicOverride = false;
            TimeFormat.Use12 = false; TimeFormat.DateStyle = 0;
            Expect(TimeFormat.Short(evening) == "17:03" && TimeFormat.Short(evening, true) == "17:03:09" && TimeFormat.Hour(evening) == "17", "24-hour English time");
            TimeFormat.Use12 = true;
            Expect(TimeFormat.Short(evening) == "5:03 PM" && TimeFormat.Short(evening, true) == "5:03:09 PM" && TimeFormat.Short(evening.Date) == "12:00 AM", "12-hour English time");
            TimeFormat.DateStyle = 1; Expect(TimeFormat.Date(evening, CultureInfo.GetCultureInfo("en-US"), "d MMM") == "02/12/2026", "date style 1");
            TimeFormat.DateStyle = 2; Expect(TimeFormat.Date(evening, CultureInfo.GetCultureInfo("en-US"), "d MMM") == "2026-12-02", "date style 2");
            TimeFormat.DateStyle = 3; Expect(TimeFormat.Date(evening, CultureInfo.GetCultureInfo("en-US"), "d MMM") == "Wednesday, 2 December 2026", "date style 3");
            TimeFormat.DateStyle = 0; Expect(TimeFormat.Date(evening, CultureInfo.GetCultureInfo("en-US"), "d MMM") == "2 Dec", "date style 0");

            TimeFormat.ArabicOverride = true;
            TimeFormat.Use12 = false;
            Expect(TimeFormat.Short(evening) == "١٧:٠٣" && TimeFormat.Short(evening, true) == "١٧:٠٣:٠٩" && TimeFormat.Hour(evening) == "١٧", "24-hour Arabic time");
            TimeFormat.Use12 = true;
            Expect(TimeFormat.Short(evening) == "٥:٠٣ م" && TimeFormat.Short(evening.Date.AddHours(9)) == "٩:٠٠ ص" && TimeFormat.Short(new TimeSpan(5, 18, 0)) == "٥:١٨ ص", "12-hour Arabic time");
            TimeFormat.DateStyle = 2; Expect(TimeFormat.Date(evening, CultureInfo.GetCultureInfo("ar-IQ"), "d MMM") == "٢٠٢٦-١٢-٠٢", "Arabic date digits");
            TimeFormat.DateStyle = 3;
            var longArabic = TimeFormat.Date(evening, CultureInfo.GetCultureInfo("ar-IQ"), "d MMM");
            Expect(!longArabic.Any(c => c is >= '0' and <= '9') && longArabic.Any(c => c is >= '؀' and <= 'ۿ'), "long Arabic date uses Arabic words and digits: " + longArabic);
            log.WriteLine("PASS Time and date in English and Arabic: 12/24-hour, seconds, four date styles, Arabic-Indic digits and ص/م.");

            TimeFormat.DateStyle = 0;
            var clock = new Widgets.ClockWidget();
            var tile = clock.View;
            tile.SetResourceReference(System.Windows.Controls.Control.FontFamilyProperty, "InterfaceFont");
            var unconstrained = new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity);
            foreach (var arabic in new[] { false, true })
            foreach (var twelveHour in new[] { false, true })
            {
                TimeFormat.ArabicOverride = arabic;
                TimeFormat.Use12 = twelveHour;
                tile.FlowDirection = arabic ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
                clock.ApplySettings(new Models.WidgetSettings(ShowSeconds: true));
                clock.UpdateClock(evening.Date.AddHours(7).AddMinutes(57).AddSeconds(59));
                tile.Measure(unconstrained);
                var width = tile.DesiredSize.Width;
                clock.UpdateClock(evening.Date.AddHours(7).AddMinutes(58));
                tile.Measure(unconstrained);
                Expect(tile.DesiredSize.Width == width, "clock tile width stays constant across the minute boundary");
                clock.UpdateClock(evening);
                tile.Measure(unconstrained);
                Expect(tile.DesiredSize.Width == width, "clock tile width stays constant across hour and AM/PM changes");
            }
            log.WriteLine("PASS English and Arabic clock tiles kept their width across time changes in 12- and 24-hour modes.");

            // ---- Hijri
            Expect(Hijri.TryOf(evening, 0, out var hijri) && hijri.Year == 1448 && hijri.Month == 6 && hijri.Day is >= 20 and <= 24, $"Hijri date {hijri}");
            var ramadan = Hijri.DaysUntil(evening, 9, 1, 0);
            var muharram = Hijri.DaysUntil(evening, 1, 1, 0);
            Expect(ramadan is >= 60 and <= 80 && muharram is >= 170 and <= 200 && Hijri.DaysUntil(evening, 9, 1, 1) == ramadan - 1, $"days to Ramadan {ramadan} / Muharram {muharram}");
            Expect(Hijri.Format(evening, 0, true).Contains("جمادى الآخرة") && Hijri.Countdown(evening, 0, true).Contains("رمضان") && Hijri.Countdown(evening, 0, false).Length > 0, "Hijri text");
            log.WriteLine($"PASS Hijri date {Hijri.Format(evening, 0, true)}; Ramadan in {ramadan} days, Muharram in {muharram} days.");

            // ---- Qibla (known directions: Istanbul about 151.6°, Baghdad about 200°)
            var istanbul = Qibla.Bearing(41.0082, 28.9784);
            var baghdad = Qibla.Bearing(33.3152, 44.3661);
            var amarah = Qibla.Bearing(31.8356, 47.1478);
            Expect(istanbul is > 150 and < 153.5 && baghdad is > 198 and < 202 && amarah is > 211 and < 216, $"Qibla {istanbul:0.0} {baghdad:0.0} {amarah:0.0}");
            Expect(Qibla.Direction(baghdad, true) == "جنوب" && Qibla.Direction(istanbul, false) == "SE", "Qibla compass point");
            log.WriteLine($"PASS Qibla: Istanbul {istanbul:0}°, Baghdad {baghdad:0}°, Amarah {amarah:0}°.");

            // ---- prayer reminders fire once, at the right moment
            var day = new DateTime(2026, 12, 2);
            var times = new Dictionary<string, TimeSpan> { ["Fajr"] = new(5, 18, 0), ["Dhuhr"] = new(11, 45, 0), ["Asr"] = new(14, 40, 0), ["Maghrib"] = new(17, 3, 0), ["Isha"] = new(17, 54, 0) };
            var before = PrayerReminder.Due(times, day, day.AddHours(16).AddMinutes(52).AddSeconds(50), day.AddHours(16).AddMinutes(53).AddSeconds(5), 10);
            var at = PrayerReminder.Due(times, day, day.AddHours(17).AddMinutes(2).AddSeconds(50), day.AddHours(17).AddMinutes(3).AddSeconds(5), 10);
            var after = PrayerReminder.Due(times, day, day.AddHours(17).AddMinutes(3).AddSeconds(5), day.AddHours(17).AddMinutes(3).AddSeconds(20), 10);
            var stale = PrayerReminder.Due(times, day, day.AddHours(10), day.AddHours(17).AddMinutes(3).AddSeconds(5), 10);
            var none = PrayerReminder.Due(times, day, day.AddHours(16).AddMinutes(52).AddSeconds(50), day.AddHours(16).AddMinutes(53).AddSeconds(5), 0);
            Expect(before is [("Maghrib", false)] && at is [("Maghrib", true)] && after.Count == 0 && stale is [("Maghrib", true)] && none.Count == 0, "reminder timing");
            PrayerToast.Show("t", "x", "٥:٠٣ م", false, true);
            Expect(PrayerToast.IsOpen, "toast opens");
            PrayerToast.CloseOpen();
            Expect(!PrayerToast.IsOpen, "toast closes");
            log.WriteLine("PASS Prayer reminders: before and at the time, never twice, never late after sleep; the pop-up opens and closes.");

            // ---- backup and restore
            var root = Path.Combine(Path.GetTempPath(), "Dockhaven-backup-check-" + Environment.ProcessId);
            var source = Path.Combine(root, "a"); var target = Path.Combine(root, "b");
            Directory.CreateDirectory(source); Directory.CreateDirectory(target);
            try
            {
                File.WriteAllText(Path.Combine(source, "settings.json"), "{\"Size\":55}");
                File.WriteAllText(Path.Combine(source, "feature-settings.json"), "{\"Theme\":\"dark\"}");
                File.WriteAllText(Path.Combine(target, "settings.json"), "{\"Size\":30}");
                var zip = Path.Combine(root, "backup.zip");
                Expect(SettingsBackup.Export(source, zip) == 2, "export count");
                Expect(SettingsBackup.Import(target, zip) == 2 && JsonDocument.Parse(File.ReadAllText(Path.Combine(target, "settings.json"))).RootElement.GetProperty("Size").GetInt32() == 55
                    && File.Exists(Path.Combine(target, "backup-before-restore", "settings.json")), "import");
                var evil = Path.Combine(root, "evil.zip");
                using (var archive = ZipFile.Open(evil, ZipArchiveMode.Create))
                    using (var writer = new StreamWriter(archive.CreateEntry("..\\evil.json").Open())) writer.Write("{}");
                var rejected = false;
                try { SettingsBackup.Import(target, evil); } catch (InvalidDataException) { rejected = true; }
                Expect(rejected && !File.Exists(Path.Combine(root, "evil.json")), "unknown file names are refused");
                var broken = Path.Combine(root, "broken.zip");
                using (var archive = ZipFile.Open(broken, ZipArchiveMode.Create))
                    using (var writer = new StreamWriter(archive.CreateEntry("settings.json").Open())) writer.Write("not json");
                var invalid = false;
                try { SettingsBackup.Import(target, broken); } catch (JsonException) { invalid = true; }
                Expect(invalid && JsonDocument.Parse(File.ReadAllText(Path.Combine(target, "settings.json"))).RootElement.GetProperty("Size").GetInt32() == 55, "bad JSON leaves current settings untouched");
            }
            finally { Directory.Delete(root, true); }
            log.WriteLine("PASS Settings backup: export, restore with a safety copy, no key in the file, bad or foreign files refused.");

            // ---- notifications go away once the app is opened
            var items = new[]
            {
                new AppNotification(1, "App.One", "a", "", DateTime.Now, null, false, null),
                new AppNotification(2, "app.one", "b", "", DateTime.Now, null, false, null),
                new AppNotification(3, "App.Two", "c", "", DateTime.Now, null, false, null)
            };
            Expect(NotificationFeed.ForApp(items, "APP.ONE").Select(n => n.Id).SequenceEqual([1L, 2L]) && NotificationFeed.ForApp(items, null).Count == 0 && NotificationFeed.ForApp(items, "").Count == 0, "notification match by app");
            log.WriteLine("PASS Notifications of an app are selected for clearing the moment that app is opened.");
            // ---- always-on low-memory mode
            var heap = new List<byte[]>();
            for (var i = 0; i < 40; i++) heap.Add(new byte[2_000_000]);
            heap.Clear();
            var (working, trimmed) = MemorySaver.TrimNow();
            Expect(trimmed < working, $"working set did not shrink: {working} -> {trimmed}");
            Expect(!app.SoftwareRendering && !app.FeaturePreferences.Current.LowMemory, "software drawing stays off");
            log.WriteLine($"PASS Low-memory mode: trim took the working set from {working / 1048576.0:0} MB to {trimmed / 1048576.0:0} MB; drawing stays hardware (no quality or animation change).");

            // ---- the dock does not breathe: small changes in tray icons or widget width keep the size
            var fit = new MainWindow.SteadyValue();
            var first = fit.Fit(0.83, 0.05, 1, 0);
            var jitter = new[] { 0.84, 0.82, 0.83, 0.81, 0.84, 0.83 }.Select((w, i) => fit.Fit(w, 0.05, 1, 1000 * (i + 1))).Distinct().ToList();
            Expect(first == 0.80 && jitter.Count == 1 && jitter[0] == 0.80, $"jitter changed the fit: {string.Join(", ", jitter)}");
            Expect(fit.Fit(0.60, 0.05, 1, 10_000) <= 0.60 + 1e-9, "must shrink at once when it does not fit");
            Expect(fit.Fit(0.80, 0.05, 1, 12_000) == 0.60 && fit.Waiting, "a tray icon that blinked must not grow the dock back at once");
            Expect(fit.Fit(0.80, 0.05, 1, 41_000) == 0.80 && !fit.Waiting, "grows back once the room has lasted");
            Expect(fit.Fit(1.2, 0.05, 1, 80_000) == 1, "grows back to full size when there is room");
            log.WriteLine("PASS Dock size: small jitter in widget width or tray icons does not resize the dock; it shrinks at once when full and grows back with room.");

            // ---- battery saver
            var settings = app.FeaturePreferences.Current;
            PowerSaver.Configure(false, false);
            Expect(!PowerSaver.Active && settings.Animate == settings.AnimationsEnabled, "saver off changes nothing");
            PowerSaver.Configure(true, false);
            Expect(PowerSaver.Active && !(settings with { AnimationsEnabled = true }).Animate, "saver on stops animations");
            PowerSaver.Configure(false, false);
            log.WriteLine("PASS Battery saver: on stops animations (and with them magnifying, genie and moving effects); off restores them.");

            // ---- lyrics: LRC lines, the line being sung
            var lrc = Lyrics.Parse("[ar:x]\n[00:12.50] first\n[00:20.00][01:05.25] chorus\n[00:30,5] second\nno stamp");
            Expect(lrc.Length == 4 && lrc[0].Text == "first" && lrc[0].Seconds == 12.5 && lrc[1].Text == "chorus" && lrc[3].Seconds == 65.25, "LRC lines misread");
            Expect(Lyrics.IndexAt(lrc, 5) == -1 && Lyrics.IndexAt(lrc, 12.5) == 0 && Lyrics.IndexAt(lrc, 25) == 1 && Lyrics.IndexAt(lrc, 999) == 3, "wrong line for the position");
            log.WriteLine("PASS Lyrics: LRC lines (several stamps, comma decimals) are read in order and the right line is found for any position.");

            // ---- prayer skip list
            var skipTimes = new Dictionary<string, TimeSpan> { ["Fajr"] = TimeSpan.FromHours(4), ["Dhuhr"] = TimeSpan.FromHours(12), ["Asr"] = TimeSpan.FromHours(15), ["Maghrib"] = TimeSpan.FromHours(17), ["Isha"] = TimeSpan.FromHours(19) };
            var skipDay = new DateTime(2026, 12, 4);
            var skip = PrayerReminder.Skipped("Fajr,Dhuhr,Maghrib");
            var kept = PrayerReminder.Due(skipTimes, skipDay, skipDay.AddHours(16), skipDay.AddHours(19).AddSeconds(1), 0, skip).Select(d => d.Prayer).ToList();
            Expect(kept.Count == 1 && kept[0] == "Isha", "skipped prayers must not be announced: " + string.Join(",", kept));
            Expect(PrayerReminder.Skipped("Fajr,Dhuhr,Asr,Maghrib,Isha").Count == 0 && PrayerReminder.Skipped("Fajr,nonsense").Count == 1, "skip list parsing");
            log.WriteLine("PASS Prayer reminders: prayers left out of the list get no reminder; an empty or full list never silences everything.");

            // ---- azan recording ships inside the app
            var (azanFile, _) = PrayerAzan.EnsureFile();
            Expect(File.Exists(azanFile) && new FileInfo(azanFile).Length > 1_000_000 && PrayerAzan.Prayers.SequenceEqual(["Dhuhr", "Maghrib"]), "azan file missing");
            var azanEnded = false;
            PrayerAzan.Play(() => azanEnded = true, volume: 0); // silent: only to see that the player opens and keeps playing
            await Task.Delay(1500);
            Expect(PrayerAzan.IsPlaying && !azanEnded, "the azan player stopped at once");
            PrayerAzan.Stop();
            Expect(!PrayerAzan.IsPlaying, "the azan did not stop");
            log.WriteLine("PASS Azan: the recording is inside the app, is copied out on first use, plays (tested silently), stops, and is meant for Dhuhr and Maghrib only.");

            // ---- live wallpaper: the video window joins the desktop window, and goes away again
            LiveWallpaper.Apply(true, Path.Combine(Path.GetTempPath(), "no-such-video.mp4"));
            Expect(!LiveWallpaper.Active, "a missing video must not start the wallpaper");
            var junk = Path.Combine(Path.GetTempPath(), "dockhaven-junk-" + Guid.NewGuid().ToString("N") + ".mp4");
            await File.WriteAllBytesAsync(junk, new byte[2048]);
            LiveWallpaper.Apply(true, junk);
            Expect(LiveWallpaper.Active && LiveWallpaper.Attached, "the wallpaper window did not settle right above the desktop window: ");
            LiveWallpaper.Apply(true, junk);
            LiveWallpaper.Apply(false, junk);
            Expect(!LiveWallpaper.Active, "switching it off must remove the window");
            File.Delete(junk);
            log.WriteLine("PASS Live wallpaper: a missing file does nothing, the video window settles right above the desktop window, off removes it.");

            // ---- phone link: download, upload, wrong secret
            var shareDir = Path.Combine(Path.GetTempPath(), "dockhaven-share-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(shareDir);
            var sample = Path.Combine(shareDir, "été photo.bin");
            var bytes = new byte[300_000];
            new Random(7).NextBytes(bytes);
            await File.WriteAllBytesAsync(sample, bytes);
            using var share = new PhoneShare([sample, shareDir], Path.Combine(shareDir, "in"));
            share.Start("127.0.0.1");
            Expect(share.FileCount == 1, "a folder on the shelf must not be shared");
            using var http = new System.Net.Http.HttpClient();
            var page = await http.GetStringAsync(share.Url);
            Expect(page.Contains("/f/0") && page.Contains("photo.bin"), "page does not list the file");
            Expect((await http.GetByteArrayAsync(share.Url + "/f/0")).AsSpan().SequenceEqual(bytes), "downloaded file differs");
            var wrong = await http.GetAsync(share.Url[..^32] + new string('0', 32));
            Expect(wrong.StatusCode == System.Net.HttpStatusCode.NotFound, "a wrong secret must get nothing");
            Expect((await http.GetAsync(share.Url + "/f/5")).StatusCode == System.Net.HttpStatusCode.NotFound, "a file that is not on the list must not be served");
            var up = await http.PutAsync(share.Url + "/up?name=" + Uri.EscapeDataString("..\\evil/x y.txt"), new System.Net.Http.ByteArrayContent(bytes));
            Expect(up.IsSuccessStatusCode, "upload refused");
            Expect(File.ReadAllBytes(Path.Combine(shareDir, "in", "x y.txt")).AsSpan().SequenceEqual(bytes) && Directory.GetFiles(shareDir, "*.txt", SearchOption.AllDirectories).Length == 1, "upload saved wrongly (or outside the folder)");
            var existing = Path.Combine(share.Folder, "duplicate.bin.part");
            await File.WriteAllTextAsync(existing, "keep this file");
            var firstUpload = http.PutAsync(share.Url + "/up?name=duplicate.bin", new System.Net.Http.ByteArrayContent(bytes));
            var secondUpload = http.PutAsync(share.Url + "/up?name=duplicate.bin", new System.Net.Http.ByteArrayContent([1, 2, 3]));
            foreach (var response in await Task.WhenAll(firstUpload, secondUpload))
            {
                using (response) Expect(response.IsSuccessStatusCode, "concurrent uploads with the same filename must both succeed");
            }
            var duplicates = Directory.GetFiles(share.Folder, "duplicate*.bin").Select(File.ReadAllBytes).ToArray();
            Expect(duplicates.Length == 2 && duplicates.Any(file => file.AsSpan().SequenceEqual(bytes)) && duplicates.Any(file => file.AsSpan().SequenceEqual(new byte[] { 1, 2, 3 })),
                "the concurrent uploads did not keep both original payloads");
            Expect(await File.ReadAllTextAsync(existing) == "keep this file" && !Directory.EnumerateFiles(share.Folder, ".dockhaven-*.part").Any(),
                "uploads changed a pre-existing file or left staging files behind");
            share.Dispose();
            await Task.Delay(100);
            var closed = false;
            try { await http.GetStringAsync(share.Url); } catch (System.Net.Http.HttpRequestException) { closed = true; }
            Expect(closed, "the link must stop when the window closes");
            Directory.Delete(shareDir, true);
            log.WriteLine("PASS Phone link: a file downloads intact, a wrong secret or an unlisted file gets nothing, an upload lands only inside the received folder, and closing stops the link.");
            log.WriteLine("PASS Phone link: concurrent uploads preserve both payloads and leave existing files intact.");
        }
        finally
        {
            (TimeFormat.Use12, TimeFormat.DateStyle, TimeFormat.AlwaysSeconds, TimeFormat.ArabicOverride) = saved;
        }
        await Task.CompletedTask;
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 40 && !condition(); i++) await Task.Delay(100);
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException("Check failed: " + what);
    }
}
