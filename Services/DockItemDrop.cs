using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Dockhaven.Models;

namespace Dockhaven.Services;

internal static class DockItemDrop
{
    internal static void Attach(Button button, DockApp app)
    {
        button.AllowDrop = true;
        button.DragOver += (_, e) => DragOver(e, app);
        button.Drop += (_, e) => Drop(e, app);
    }

    internal static bool DragOver(DragEventArgs e, DockApp app)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
        var effect = Directory.Exists(app.ExecutablePath) ? DragDropEffects.Move
            : IsApp(app.ExecutablePath)
                ? (e.AllowedEffects.HasFlag(DragDropEffects.Link) ? DragDropEffects.Link : DragDropEffects.Copy)
                : DragDropEffects.None;
        if (effect == DragDropEffects.None) return false;
        e.Effects = e.AllowedEffects & effect;
        e.Handled = true;
        return true;
    }

    internal static bool Drop(DragEventArgs e, DockApp app)
    {
        if (!DragOver(e, app)) return false;
        if (e.Effects == DragDropEffects.None || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return true;
        paths = paths.Where(path => File.Exists(path) || Directory.Exists(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (paths.Length == 0)
        {
            e.Effects = DragDropEffects.None;
            return true;
        }
        try
        {
            if (e.Effects == DragDropEffects.Move)
            {
                if (MessageBox.Show(UiText.Format("DockMoveConfirm", paths.Length, app.ExecutablePath), UiText.Get("DropOnDockItems"),
                    MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                {
                    e.Effects = DragDropEffects.None;
                    return true;
                }
                foreach (var path in paths)
                {
                    var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (name.Length == 0) continue;
                    var destination = Path.Combine(app.ExecutablePath, name);
                    if (StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(path), Path.GetFullPath(destination))) continue;
                    if (Directory.Exists(path))
                        Microsoft.VisualBasic.FileIO.FileSystem.MoveDirectory(path, destination, Microsoft.VisualBasic.FileIO.UIOption.AllDialogs);
                    else
                        Microsoft.VisualBasic.FileIO.FileSystem.MoveFile(path, destination, Microsoft.VisualBasic.FileIO.UIOption.AllDialogs);
                }
            }
            else
            {
                var info = new ProcessStartInfo(app.ExecutablePath) { UseShellExecute = false };
                foreach (var path in paths) info.ArgumentList.Add(path);
                Process.Start(info)?.Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            e.Effects = DragDropEffects.None;
            if (ex is not OperationCanceledException)
                MessageBox.Show(ex.Message, UiText.Get("DropOnDockItems"), MessageBoxButton.OK, MessageBoxImage.Error);
        }
        return true;
    }

    private static bool IsApp(string path) => path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(path);
}
