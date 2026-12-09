using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Dockhaven.Models;
using Dockhaven.Services;

namespace Dockhaven.Widgets;

internal sealed class UsbEjectWidget : DockWidget
{
    private readonly Button _tile;

    public UsbEjectWidget()
    {
        _tile = Ui.Tile(Ui.Icon("IconUsbEject", 16), async (_, _) => await ShowDrives(), 8);
        _tile.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("[Widget_usbeject]") { Source = UiText.Current });
        _tile.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,
            new System.Windows.Data.Binding("[Widget_usbeject]") { Source = UiText.Current });
    }

    public override string Id => WidgetIds.UsbEject;
    public override FrameworkElement View => _tile;
    public override bool IsPopupOpen => _tile.ContextMenu?.IsOpen == true;
    public override void ClosePopup()
    {
        if (_tile.ContextMenu is { } menu) menu.IsOpen = false;
    }

    // The tile leaves the bar when the last drive goes; its drive list must not stay open behind it.
    public override void Stop() => ClosePopup();

    private async Task ShowDrives()
    {
        _tile.IsEnabled = false;
        try
        {
            var drives = await Task.Run(UsbStorage.Read);
            if (!_tile.IsLoaded) return;
            var menu = new ContextMenu { PlacementTarget = _tile, Placement = PlacementMode.MousePoint };
            foreach (var drive in drives)
            {
                var item = new MenuItem { Header = drive.Label };
                item.Click += async (_, _) =>
                {
                    var ejected = await Task.Run(() => UsbStorage.Eject(drive));
                    if (ejected) UsbStorage.Refresh();
                    MessageBox.Show(UiText.Get(ejected ? "UsbEjected" : "UsbEjectFailed"), drive.Label,
                        MessageBoxButton.OK, ejected ? MessageBoxImage.Information : MessageBoxImage.Warning);
                };
                menu.Items.Add(item);
            }
            if (drives.Count == 0) menu.Items.Add(new MenuItem { Header = UiText.Get("UsbNoDrives"), IsEnabled = false });
            _tile.ContextMenu = menu;
            menu.IsOpen = true;
        }
        catch (Exception ex) when (ex is COMException or System.Management.ManagementException or UnauthorizedAccessException)
        {
            AppLog.Write($"USB storage enumeration: {ex.Message}");
            MessageBox.Show(UiText.Get("UsbReadFailed"), "Dockhaven", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { _tile.IsEnabled = true; }
    }
}
