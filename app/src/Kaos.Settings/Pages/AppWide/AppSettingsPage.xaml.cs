using System.Windows.Controls;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.AppWide;

/// <summary>The App settings page: settings in app.json, which apply whichever profile is loaded.</summary>
public partial class AppSettingsPage : UserControl
{
    public AppSettingsPage(PageContext context)
    {
        InitializeComponent();
        DataContext = new AppSettingsPageViewModel(context);
    }
}
