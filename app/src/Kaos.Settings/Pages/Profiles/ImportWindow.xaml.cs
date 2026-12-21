using System.ComponentModel;
using System.Windows;

namespace Kaos.Settings.Pages.Profiles;

/// <summary>The import as a modal dialog: a view over an <see cref="ImportViewModel"/>, closed when the import ends.</summary>
public partial class ImportWindow : Window
{
    private readonly ImportViewModel _model;
    private bool _closing;

    public ImportWindow(ImportViewModel model, Window? owner)
    {
        InitializeComponent();
        _model = model;
        DataContext = model;
        if (owner is { IsVisible: true })
            Owner = owner;
        else
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        model.PropertyChanged += OnModelPropertyChanged;
        Closed += (_, _) => model.PropertyChanged -= OnModelPropertyChanged;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Not halfway through writing the files
        e.Cancel = _model.ImportCommand.IsRunning;
        _closing = !e.Cancel;
        base.OnClosing(e);
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Cancel and Close end the import
        if (e.PropertyName == nameof(ImportViewModel.IsOpen) && !_model.IsOpen && IsVisible && !_closing)
            Close();
    }
}
