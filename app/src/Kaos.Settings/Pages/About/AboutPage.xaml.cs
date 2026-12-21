using System.Windows.Controls;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.About;

/// <summary>The About page: version, engine status, folders and licences.</summary>
public partial class AboutPage : UserControl
{
    public AboutPage(PageContext context)
    {
        InitializeComponent();
        DataContext = new AboutPageViewModel(context);
    }
}
