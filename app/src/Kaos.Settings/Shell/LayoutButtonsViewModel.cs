using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kaos.Core.Protocol;
using Kaos.Settings.Services;

namespace Kaos.Settings.Shell;

/// <summary>
/// Save and Revert for the engine's thumbnail or client positions, in the window's top bar. They work on
/// the engine's current profile, so they're on only while the engine runs, the window edits that profile,
/// and the engine says the positions differ from the saved ones (<see cref="Changed"/>). The engine is asked
/// again when it connects or loads another profile, when it announces a layout change, after Save or
/// Revert, and on the window's timer (<see cref="PollAsync"/>; client windows moved by hand raise no event).
/// </summary>
public sealed class LayoutButtonsViewModel : ObservableObject
{
    private readonly IEngineConnection _engine;
    private readonly Editing.EditingSession _session;
    private bool _changed;
    private string? _error;
    private int _query;
    private int _pending;

    public LayoutButtonsViewModel(PageContext context, LayoutTarget target)
    {
        _engine = context.Engine;
        _session = context.Session;
        Target = target;
        SaveCommand = new AsyncRelayCommand(() => RunAsync(LayoutOperation.Save), () => CanUse);
        RevertCommand = new AsyncRelayCommand(() => RunAsync(LayoutOperation.Revert), () => CanUse);
        _engine.PropertyChanged += OnEnginePropertyChanged;
        _engine.LayoutChanged += (_, changed) =>
        {
            if (changed == Target)
                _ = RefreshAsync();
        };
        _session.PropertyChanged += (_, _) => UpdateCommands();
        if (_engine.IsConnected)
            _ = RefreshAsync();
    }

    public LayoutTarget Target { get; }

    public IAsyncRelayCommand SaveCommand { get; }

    public IAsyncRelayCommand RevertCommand { get; }

    /// <summary>The engine's last answer: the positions differ from the saved ones.</summary>
    public bool Changed
    {
        get => _changed;
        private set
        {
            if (SetProperty(ref _changed, value))
                UpdateCommands();
        }
    }

    /// <summary>The engine runs, uses the edited profile and has positions to save or revert.</summary>
    public bool CanUse => _engine.IsConnected && _session.IsEditingCurrentProfile && Changed;

    /// <summary>The engine's message when the last Save or Revert failed, or null.</summary>
    public string? Error { get => _error; private set => SetProperty(ref _error, value); }

    /// <summary>Asks the engine whether the positions differ from the saved ones; only the latest answer counts.</summary>
    public async Task RefreshAsync()
    {
        var id = ++_query;
        if (!_engine.IsConnected)
        {
            Changed = false;
            return;
        }
        LayoutResult result;
        _pending++;
        try
        {
            result = await _engine.LayoutAsync(Target, LayoutOperation.Query);
        }
        finally
        {
            _pending--;
        }
        if (id == _query)
            Changed = result.Error is null && result.Changed;
    }

    /// <summary>The timer's check: nothing while the engine isn't running or an answer is still awaited.</summary>
    public Task PollAsync() => _engine.IsConnected && _pending == 0 ? RefreshAsync() : Task.CompletedTask;

    private async Task RunAsync(LayoutOperation operation)
    {
        Error = null;
        var result = await _engine.LayoutAsync(Target, operation);
        Error = result.Error;
        await RefreshAsync();
    }

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IEngineConnection.IsConnected))
            Error = null;
        if (e.PropertyName is nameof(IEngineConnection.IsConnected) or nameof(IEngineConnection.CurrentProfile))
            _ = RefreshAsync();
        UpdateCommands();
    }

    private void UpdateCommands()
    {
        OnPropertyChanged(nameof(CanUse));
        SaveCommand.NotifyCanExecuteChanged();
        RevertCommand.NotifyCanExecuteChanged();
    }
}
