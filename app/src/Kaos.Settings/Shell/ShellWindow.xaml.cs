using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Kaos.Settings.Services;

namespace Kaos.Settings.Shell;

public partial class ShellWindow : Window
{
    private ShellViewModel? _model;
    private bool _closeConfirmed;
    private DispatcherTimer? _layoutTimer;

    public ShellWindow()
    {
        InitializeComponent();
    }

    /// <summary>Sets up the window once the services exist, and shows the start page (the --page option, or Profiles).</summary>
    public void Initialize(PageContext context, string? startPage)
    {
        var model = _model = new ShellViewModel(context);
        DataContext = _model;
        // Exit from the engine's tray closes this window too (still asking about unsaved changes)
        context.Engine.Exiting += (_, _) =>
        {
            if (IsClosed)
                return;
            try
            {
                Close();
            }
            catch (InvalidOperationException)
            {
                // Already closing
            }
        };
        // Asks the engine whether the layouts moved, while it runs (client windows moved by hand raise no event)
        _layoutTimer = new DispatcherTimer(ShellViewModel.LayoutPollInterval, DispatcherPriority.Background, async (_, _) => await model.PollLayoutsAsync(), Dispatcher)
        {
            IsEnabled = context.Engine.IsConnected,
        };
        context.Engine.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(IEngineConnection.IsConnected) && _layoutTimer is not null)
                _layoutTimer.IsEnabled = context.Engine.IsConnected;
        };
        if (startPage is null || !_model.Navigate(startPage))
            _model.SelectedPage = _model.Pages[0];
    }

    /// <summary>Shows a page by its key. Used by <see cref="PageContext.Navigate"/>.</summary>
    public void Navigate(string key) => _model?.Navigate(key);

    /// <summary>Brings the window to the front, as when the settings are opened a second time.</summary>
    public void BringToFront()
    {
        if (IsClosed)
            return;
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Show();
        Activate();
        // Activate alone may only flash the taskbar button
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>True once the window has closed; the process should then be on its way out.</summary>
    public bool IsClosed { get; private set; }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        _layoutTimer?.Stop();
        _layoutTimer = null;
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closeConfirmed || _model is null || e.Cancel)
            return;
        CommitPendingEdit();
        if (!_model.Session.IsDirty)
            return;
        e.Cancel = true;
        // Asked after this handler returns: the window can't be closed from inside its own Closing
        Dispatcher.BeginInvoke(async () =>
        {
            if (await _model.Session.ConfirmCloseAsync())
            {
                _closeConfirmed = true;
                Close();
            }
        });
    }

    private async void OnSaveExecuted(object sender, ExecutedRoutedEventArgs e)
    {
        if (_model is null)
            return;
        CommitPendingEdit();
        await _model.SaveAsync();
    }

    private async void OnCancelChangesClick(object sender, RoutedEventArgs e)
    {
        if (_model is null)
            return;
        if (await _model.Context.Prompts.ConfirmAsync("Cancel changes", "Throw away every unsaved change?", "OK", destructive: true, cancelText: "Keep editing"))
            _model.Discard();
    }

    /// <summary>
    /// A text box bound with the default LostFocus trigger hasn't passed its text on while it still has
    /// focus (Ctrl+S pressed while typing): pass it on now, so the save includes it.
    /// </summary>
    private static void CommitPendingEdit()
    {
        if (Keyboard.FocusedElement is TextBox box)
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        else if (Keyboard.FocusedElement is ComboBox { IsEditable: true } combo)
            combo.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
    }
}
