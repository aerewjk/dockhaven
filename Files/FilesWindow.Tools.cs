using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Dockhaven.Services;
using static Dockhaven.Files.FileKinds;

namespace Dockhaven.Files;

internal sealed partial class FilesWindow
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tiff", ".webp" };

    private async void ShowFileUsers(string path)
    {
        try
        {
            var names = await Task.Run(() => FileUsers.Read(path));
            if (IsVisible) MessageBox.Show(this, names.Length == 0
                ? L("Kullanan uygulama bulunamadı.", "Windows reported no apps using this item.", "لم يعثر Windows على تطبيقات تستخدم هذا العنصر.")
                : string.Join(Environment.NewLine, names), "Dockhaven");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            if (IsVisible) MessageBox.Show(this, ex.Message, "Dockhaven");
        }
    }

    private async void ResizeImage(string path)
    {
        var dialog = new SaveFileDialog
        {
            Title = L("Resim kopyasını kaydet", "Save resized copy", "حفظ نسخة بالحجم الجديد"),
            FileName = Path.GetFileNameWithoutExtension(path) + "-resized",
            Filter = "PNG (*.png)|*.png",
            InitialDirectory = Path.GetDirectoryName(path)
        };
        var selection = new System.Windows.Controls.ComboBox { ItemsSource = new[] { 640, 1280, 1920, 2560 }, SelectedIndex = 1 };
        var confirm = new System.Windows.Controls.Button { Content = L("Devam", "Continue", "متابعة"), IsDefault = true, Margin = new Thickness(0, 12, 0, 0) };
        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(selection);
        panel.Children.Add(confirm);
        var size = new Window { Owner = this, Title = L("En uzun kenar (px)", "Longest edge (px)", "الضلع الأطول (بكسل)"),
            Width = 270, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        confirm.Click += (_, _) => size.DialogResult = true;
        if (size.ShowDialog() != true || dialog.ShowDialog(this) != true) return;
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(dialog.FileName), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, L("Yeni bir ad seçin.", "Choose a different output name.", "اختر اسمًا مختلفًا للنسخة."), "Dockhaven");
            return;
        }
        var max = (int)selection.SelectedItem;
        var output = dialog.FileName;
        try
        {
            await Task.Run(() =>
            {
                using var input = File.OpenRead(path);
                var dimensions = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                input.Position = 0;
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = input;
                if (dimensions.PixelWidth >= dimensions.PixelHeight)
                    bitmap.DecodePixelWidth = Math.Min(max, dimensions.PixelWidth);
                else bitmap.DecodePixelHeight = Math.Min(max, dimensions.PixelHeight);
                bitmap.EndInit();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                var temp = Path.Combine(Path.GetDirectoryName(output)!, Guid.NewGuid() + ".tmp");
                try
                {
                    using (var stream = new FileStream(temp, FileMode.CreateNew)) encoder.Save(stream);
                    File.Move(temp, output, overwrite: false);
                }
                finally { File.Delete(temp); }
            });
            if (IsVisible) AfterChange(Path.GetDirectoryName(dialog.FileName)!, [dialog.FileName]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or InvalidOperationException)
        {
            if (IsVisible) MessageBox.Show(this, ex.Message, "Dockhaven");
        }
    }

    private void CompareItems(string first, string second)
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\WinMergeU.exe";
        var executable = new[]
        {
            Registry.CurrentUser.OpenSubKey(key), Registry.LocalMachine.OpenSubKey(key)
        }.Select(entry => { using (entry) return entry?.GetValue(null) as string; })
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinMerge", "WinMergeU.exe"))
            .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "WinMerge", "WinMergeU.exe"))
            .FirstOrDefault(File.Exists);
        if (executable is null)
        {
            MessageBox.Show(this, L("WinMerge kurulu değil.", "Install WinMerge to compare these items.", "ثبّت WinMerge لمقارنة هذين العنصرين."), "Dockhaven");
            return;
        }
        var start = new ProcessStartInfo(executable) { ArgumentList = { "/wl", "/wr", first, second } };
        try { using var process = Process.Start(start); }
        catch (Win32Exception ex) { MessageBox.Show(this, ex.Message, "Dockhaven"); }
    }
}
