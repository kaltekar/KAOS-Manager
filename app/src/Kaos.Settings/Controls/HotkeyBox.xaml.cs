using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Kaos.Core.Settings;
using Kaos.Core.Hotkeys;
using Kaos.Settings.Services;

namespace Kaos.Settings.Controls;

/// <summary>
/// A <see cref="Hotkey"/>, typed ("Ctrl + Shift + F1") and checked as it's typed, or recorded through the
/// engine with the Record button. Bind <see cref="Hotkey"/> two-way. A valid text is passed on at once;
/// while the text isn't a hotkey the error shows under the box, <see cref="HasError"/> is true and
/// <see cref="Hotkey"/> keeps its last good value. An empty box, or the clear button, sets it to null.
/// Recording needs the engine, so the button is disabled (with a tooltip saying why) while it isn't running.
/// Bind <see cref="Problem"/> to show a problem with a valid hotkey (used elsewhere, say) as a red outline
/// with the text as the box's tooltip.
/// </summary>
public partial class HotkeyBox : UserControl
{
    public static readonly DependencyProperty HotkeyProperty = DependencyProperty.Register(
        nameof(Hotkey), typeof(Hotkey), typeof(HotkeyBox),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((HotkeyBox)d).ShowHotkey(force: false)));

    /// <summary>The connection used for recording. Left unset, the app's own connection is used.</summary>
    public static readonly DependencyProperty EngineProperty = DependencyProperty.Register(
        nameof(Engine), typeof(IEngineConnection), typeof(HotkeyBox), new PropertyMetadata(null, (d, e) => ((HotkeyBox)d).OnEngineChanged(e)));

    private static readonly DependencyPropertyKey HasErrorKey = DependencyProperty.RegisterReadOnly(
        nameof(HasError), typeof(bool), typeof(HotkeyBox), new PropertyMetadata(false));

    public static readonly DependencyProperty HasErrorProperty = HasErrorKey.DependencyProperty;

    private static readonly DependencyPropertyKey IsRecordingKey = DependencyProperty.RegisterReadOnly(
        nameof(IsRecording), typeof(bool), typeof(HotkeyBox), new PropertyMetadata(false));

    public static readonly DependencyProperty IsRecordingProperty = IsRecordingKey.DependencyProperty;

    /// <summary>A problem with the hotkey (it's also used elsewhere, say): outlined in red, the text as the tooltip. Null when fine.</summary>
    public static readonly DependencyProperty ProblemProperty = DependencyProperty.Register(
        nameof(Problem), typeof(string), typeof(HotkeyBox), new PropertyMetadata(null, (d, _) => ((HotkeyBox)d).UpdateLook()));

    /// <summary>How long recording waits for keys.</summary>
    public static readonly TimeSpan RecordTimeout = TimeSpan.FromSeconds(15);

    private IEngineConnection? _subscribed;
    private bool _updatingText;
    private DispatcherTimer? _countdown;
    private DateTime _recordEnds;
    private DateTime _recordingEndedAt;
    private bool _clickIsStop;

    public HotkeyBox()
    {
        InitializeComponent();
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) => OnUnloaded();
        ShowHotkey(force: true);
    }

    public Hotkey? Hotkey { get => (Hotkey?)GetValue(HotkeyProperty); set => SetValue(HotkeyProperty, value); }

    public IEngineConnection? Engine { get => (IEngineConnection?)GetValue(EngineProperty); set => SetValue(EngineProperty, value); }

    /// <summary>The text isn't a valid hotkey (so <see cref="Hotkey"/> wasn't changed by it).</summary>
    public bool HasError { get => (bool)GetValue(HasErrorProperty); private set => SetValue(HasErrorKey, value); }

    public bool IsRecording { get => (bool)GetValue(IsRecordingProperty); private set => SetValue(IsRecordingKey, value); }

    public string? Problem { get => (string?)GetValue(ProblemProperty); set => SetValue(ProblemProperty, value); }

    private IEngineConnection? EffectiveEngine => Engine ?? App.Services?.Engine;

    private void ShowHotkey(bool force)
    {
        if (IsRecording)
            return;
        // Leave the text alone while it already means this hotkey, so typing isn't disturbed
        if (!force && Hotkey is { } current && Core.Hotkeys.Hotkey.TryParse(InputBox.Text, out var typed, out _) && typed.Equals(current))
            return;
        _updatingText = true;
        InputBox.Text = Hotkey?.ToString() ?? "";
        _updatingText = false;
        ShowStatus(null);
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText)
            return;
        if (string.IsNullOrWhiteSpace(InputBox.Text))
        {
            // An empty box is no hotkey
            ShowStatus(null);
            if (Hotkey is not null)
                Hotkey = null;
        }
        else if (Core.Hotkeys.Hotkey.TryParse(InputBox.Text, out var hotkey, out var error))
        {
            ShowStatus(null);
            if (!hotkey.Equals(Hotkey))
                Hotkey = hotkey;
        }
        else
        {
            ShowStatus(error, isError: true);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && HasError)
        {
            ShowHotkey(force: true);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !HasError)
        {
            ShowHotkey(force: true); // the hotkey's own spelling
        }
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Show the hotkey as it's written in the file; an invalid text stays, with its error, to be fixed
        if (!HasError)
            ShowHotkey(force: true);
    }

    // A press on Stop ends the recording in the engine at once, and its answer can arrive before the
    // click completes: that click mustn't start a new recording.
    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        if (IsRecording)
            return;
        Hotkey = null;
        ShowHotkey(force: true);
    }

    private void OnRecordMouseDown(object sender, MouseButtonEventArgs e) =>
        _clickIsStop = IsRecording || DateTime.UtcNow - _recordingEndedAt < TimeSpan.FromSeconds(1);

    private async void OnRecordClick(object sender, RoutedEventArgs e)
    {
        if (_clickIsStop && !IsRecording)
        {
            _clickIsStop = false;
            return;
        }
        _clickIsStop = false;
        if (IsRecording)
        {
            // Stop. A mouse click here already stopped it in the engine (the button is the stop area);
            // this covers Space or Enter on the focused button.
            _ = EffectiveEngine?.CancelRecordAsync();
            return;
        }
        if (EffectiveEngine is not { IsConnected: true } engine)
            return;
        IsRecording = true;
        ShowRecording(true);

        RecordResult result;
        try
        {
            result = await engine.RecordHotkeyAsync(RecordTimeout, StopArea());
        }
        finally
        {
            IsRecording = false;
            _recordingEndedAt = DateTime.UtcNow;
            ShowRecording(false);
            UpdateRecordButton();
        }

        if (result.Hotkey is { } recorded)
        {
            Hotkey = recorded;
            ShowHotkey(force: true);
        }
        else
        {
            ShowHotkey(force: true);
            ShowStatus(result.Error ?? "Recording stopped. Nothing was recorded.", isError: result.Error is not null);
        }
    }

    /// <summary>The Stop button on screen, in physical pixels: a left click there stops recording instead of being recorded.</summary>
    private PixelRect? StopArea()
    {
        if (PresentationSource.FromVisual(RecordButton) is null)
            return null;
        RecordButton.UpdateLayout();
        var topLeft = RecordButton.PointToScreen(new Point(0, 0));
        var bottomRight = RecordButton.PointToScreen(new Point(RecordButton.ActualWidth, RecordButton.ActualHeight));
        return new PixelRect((int)Math.Floor(topLeft.X), (int)Math.Floor(topLeft.Y),
            (int)Math.Ceiling(bottomRight.X - topLeft.X), (int)Math.Ceiling(bottomRight.Y - topLeft.Y));
    }

    /// <summary>
    /// Recording looks unmistakable: the box is outlined in the accent color and asks for the keys, the
    /// button turns into Stop, and the line below counts down to the timeout.
    /// </summary>
    private void ShowRecording(bool recording)
    {
        InputBox.IsReadOnly = recording;
        RecordIcon.Text = recording ? "\uE71A" : "\uE7C8"; // Stop / Record
        RecordText.Text = recording ? "Stop" : "Record";
        RecordButton.IsEnabled = true;
        RecordButton.ToolTip = recording ? "Stop" : "Record";
        if (recording)
        {
            _updatingText = true;
            InputBox.Text = "Press keys or a mouse button…";
            _updatingText = false;
            UpdateLook();
            _recordEnds = DateTime.UtcNow + RecordTimeout;
            _countdown ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => ShowCountdown(), Dispatcher);
            _countdown.Start();
            ShowCountdown();
        }
        else
        {
            _countdown?.Stop();
            UpdateLook();
        }
    }

    private void ShowCountdown()
    {
        var left = Math.Max(0, (int)Math.Ceiling((_recordEnds - DateTime.UtcNow).TotalSeconds));
        ShowStatus($"Let go to finish, Esc cancels ({left} s)");
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
    }

    private void ShowStatus(string? text, bool isError = false)
    {
        if (IsRecording && text is null)
            return;
        HasError = isError;
        StatusText.Text = text ?? "";
        StatusText.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "SystemFillColorCriticalBrush" : "TextFillColorSecondaryBrush");
        UpdateLook();
    }

    private const string TypingTip = "Key names joined by +, the trigger last: Ctrl + Shift + F1, CapsLock + 3, XButton1";

    /// <summary>
    /// The box's outline and tooltip: the accent while recording, red for text that isn't a hotkey or for a
    /// <see cref="Problem"/> (then the tooltip), otherwise the theme's. The clear button is enabled while
    /// there's something to clear.
    /// </summary>
    private void UpdateLook()
    {
        var problem = IsRecording || HasError ? null : Problem;
        if (IsRecording)
            Outline.SetResourceReference(Border.BorderBrushProperty, "AccentFillColorDefaultBrush");
        else if (HasError || problem is not null)
            Outline.SetResourceReference(Border.BorderBrushProperty, "SystemFillColorCriticalBrush");
        else
            Outline.BorderBrush = Brushes.Transparent;
        InputBox.ToolTip = problem ?? TypingTip;
        ClearButton.IsEnabled = !IsRecording && (Hotkey is not null || InputBox.Text.Length > 0);
    }

    private void OnEngineChanged(DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded)
            Subscribe();
    }

    private void Subscribe()
    {
        var engine = EffectiveEngine;
        if (!ReferenceEquals(engine, _subscribed))
        {
            if (_subscribed is not null)
                _subscribed.PropertyChanged -= OnEnginePropertyChanged;
            _subscribed = engine;
            if (engine is not null)
                engine.PropertyChanged += OnEnginePropertyChanged;
        }
        UpdateRecordButton();
    }

    private void OnUnloaded()
    {
        if (_subscribed is not null)
            _subscribed.PropertyChanged -= OnEnginePropertyChanged;
        _subscribed = null;
        _countdown?.Stop();
        // Nobody is left to receive the keys, and the engine would keep them from every program meanwhile
        if (IsRecording)
            _ = EffectiveEngine?.CancelRecordAsync();
    }

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IEngineConnection.IsConnected))
            UpdateRecordButton();
    }

    private void UpdateRecordButton()
    {
        if (IsRecording)
            return;
        var connected = EffectiveEngine?.IsConnected == true;
        RecordButton.IsEnabled = connected;
        RecordButton.ToolTip = connected
            ? "Record"
            : "Record (needs the engine running)";
    }
}
