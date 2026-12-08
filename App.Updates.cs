using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using Dockhaven.Services;

namespace Dockhaven;

public partial class App
{
    private bool _checkingUpdate;
    private string? _updateInstaller;

    private async Task CheckForUpdatesAfterStartupAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        if (!_exiting) await CheckForUpdatesAsync();
    }

    internal async Task CheckForUpdatesAsync(Window? owner = null)
    {
        MessageBoxResult Show(string message, MessageBoxButton buttons = MessageBoxButton.OK)
        {
            var defaultResult = buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.OK;
            return owner?.IsVisible == true
                ? MessageBox.Show(owner, message, "Dockhaven", buttons, MessageBoxImage.None, defaultResult)
                : MessageBox.Show(message, "Dockhaven", buttons, MessageBoxImage.None, defaultResult);
        }

        if (!ReleaseUpdate.IsRepository(ReleaseUpdate.Repository))
        {
            Show(T("This build has no update feed. Install a Dockhaven release from GitHub to receive updates.",
                "لا يحتوي هذا الإصدار على مصدر تحديثات. ثبّت إصدار Dockhaven من GitHub لتلقي التحديثات."));
            return;
        }
        if (_checkingUpdate)
        {
            if (owner is not null) Show(T("An update check is in progress.", "جارٍ التحقق من التحديثات."));
            return;
        }

        _checkingUpdate = true;
        var approved = false;
        string? partial = null;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                if (owner is not null) Show(T("Reopen Dockhaven without administrator privileges to check for updates.",
                    "أعد فتح Dockhaven دون صلاحيات المسؤول للتحقق من التحديثات."));
                return;
            }
            var installed = ReleaseUpdate.IsInstalled();
            var update = await ReleaseUpdate.CheckAsync(ReleaseUpdate.Repository!, Version.Parse(AboutWindow.Version), installed);
            if (_exiting) return;
            if (update is null)
            {
                if (owner is not null) Show(T("Dockhaven is up to date.", "لديك أحدث إصدار من Dockhaven."));
                return;
            }
            var prompt = installed
                ? T($"Dockhaven {update.Version} is available. Download it and restart Dockhaven to install?",
                    $"يتوفر Dockhaven {update.Version}. هل تريد تنزيله وإعادة تشغيل Dockhaven لتثبيته؟")
                : T($"Dockhaven {update.Version} is available. Open the portable download?",
                    $"يتوفر Dockhaven {update.Version}. هل تريد فتح رابط التنزيل للنسخة المحمولة؟");
            if (Show(prompt, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            approved = true;
            if (!installed)
            {
                Process.Start(new ProcessStartInfo(update.Download.AbsoluteUri) { UseShellExecute = true })?.Dispose();
                return;
            }

            var folder = Path.Combine(DataDirectory, "updates");
            partial = Path.Combine(folder, $"download-{Guid.NewGuid():N}.tmp");
            await update.DownloadAsync(partial);
            if (_exiting) return;
            var installer = Path.Combine(folder, "Dockhaven-Setup.exe");
            File.Move(partial, installer, overwrite: true);
            _updateInstaller = installer;
            ExitDock();
            if (!_exiting) _updateInstaller = null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or
            JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OperationCanceledException or Win32Exception)
        {
            AppLog.Write($"Update failed: {ex.Message}");
            if (!_exiting && (owner is not null || approved))
                Show(T("Dockhaven could not check or prepare the update. Try again from About Dockhaven.",
                    "تعذّر على Dockhaven التحقق من التحديث أو تجهيزه. أعد المحاولة من نافذة «عن Dockhaven»."));
        }
        finally
        {
            if (partial is not null)
                try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            _checkingUpdate = false;
        }
    }

    private bool StartUpdateInstaller(string installer)
    {
        try
        {
            var start = new ProcessStartInfo(installer) { UseShellExecute = true };
            foreach (var argument in new[] { "/SP-", "/SILENT", "/NORESTART", "/DOCKHAVENUPDATE=1",
                $"/DIR={Path.GetDirectoryName(Environment.ProcessPath)}" })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is not null) return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            AppLog.Write($"Could not start update installer: {ex.Message}");
        }
        MessageBox.Show(T("The update installer could not start. Dockhaven will reopen.",
            "تعذّر بدء تثبيت التحديث. سيُفتح Dockhaven من جديد."), "Dockhaven");
        return false;
    }
}
