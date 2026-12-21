using System.Windows.Controls;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Groups;

/// <summary>The Groups page: character groups and their order.</summary>
public partial class GroupsPage : UserControl
{
    public GroupsPage(PageContext context)
    {
        InitializeComponent();
        DataContext = new GroupsPageViewModel(context);
    }
}
