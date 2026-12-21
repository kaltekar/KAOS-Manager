using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>The Profiles page: the list of profiles (the selection is the active profile) and the active profile's own settings.</summary>
public partial class ProfilesPage : UserControl, IProfileDialogs
{
    private const string Filter = "Profiles (*.json)|*.json";
    private readonly ProfilesPageViewModel _model;

    public ProfilesPage(PageContext context)
    {
        InitializeComponent();
        _model = new ProfilesPageViewModel(context, new WindowsRecycleBin(), this);
        DataContext = _model;
        // Keep the active profile in view: on opening the page, and when it changes (here or from the engine)
        Loaded += (_, _) => ShowSelected();
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProfilesPageViewModel.SelectedProfile))
                Dispatcher.BeginInvoke(ShowSelected);
        };
    }

    private void ShowSelected()
    {
        if (_model.SelectedProfile is { } row)
            ProfileList.ScrollIntoView(row);
    }

    /// <summary>The user picked another profile: load it. Afterwards the list shows the active profile again (the picked one, or the old one when cancelled).</summary>
    private void OnProfileSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ProfileList.SelectedItem is not ProfileRow { IsActive: false } row)
            return;
        // After the list has finished its own update, so the selection can be put back
        Dispatcher.BeginInvoke(async () =>
        {
            if (_model.SelectCommand.CanExecute(row))
                await _model.SelectCommand.ExecuteAsync(row);
            // Without replacing the binding
            ProfileList.SetCurrentValue(Selector.SelectedItemProperty, _model.SelectedProfile);
        });
    }

    /// <summary>The ⋯ button opens its menu.</summary>
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } button)
            return;
        menu.DataContext = DataContext;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    IReadOnlyList<string>? IProfileDialogs.PickFilesToImport(string initialFolder)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import profiles",
            Filter = Filter,
            Multiselect = true,
            InitialDirectory = initialFolder,
        };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileNames : null;
    }

    string? IProfileDialogs.PickExportFile(string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export profile",
            Filter = Filter,
            FileName = fileName,
            DefaultExt = ".json",
            AddExtension = true,
            OverwritePrompt = true,
        };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    void IProfileDialogs.ShowImport(ImportViewModel import) =>
        new ImportWindow(import, Window.GetWindow(this)).ShowDialog();
}
