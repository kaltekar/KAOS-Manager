using System.Windows.Controls;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Thumbnails;

/// <summary>The Thumbnails page: every thumbnail setting: opacity, size, label, borders.</summary>
public partial class ThumbnailsPage : UserControl
{
    public ThumbnailsPage(PageContext context)
    {
        InitializeComponent();
        DataContext = new ThumbnailsPageViewModel(context);
    }
}
