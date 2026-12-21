using System.Windows.Controls;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Characters;

/// <summary>The Characters page: the characters in the profile, and each one's hotkey, colors, options and positions.</summary>
public partial class CharactersPage : UserControl
{
    public CharactersPage(PageContext context)
    {
        InitializeComponent();
        DataContext = new CharactersPageViewModel(context);
    }
}
