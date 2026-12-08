namespace Dockhaven;

public partial class MainWindow
{
    private IslandWindow? _island;

    /// <summary>Shows or hides the top-centre island to match the setting.</summary>
    private void ApplyIsland()
    {
        var on = _preferences.Current.Island && !((App)System.Windows.Application.Current).Smoke;
        if (on && _island is null)
        {
            _island = new IslandWindow();
            _island.Show();
        }
        else if (!on && _island is not null)
        {
            _island.Close();
            _island = null;
        }
    }
}
