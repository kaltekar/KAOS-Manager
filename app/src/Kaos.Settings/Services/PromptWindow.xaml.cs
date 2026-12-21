using System.Windows;
using System.Windows.Controls;

namespace Kaos.Settings.Services;

/// <summary>A small dialog in the app's theme: a heading, a message, an optional text box and a row of buttons.</summary>
public partial class PromptWindow : Window
{
    private Func<string, string?>? _validate;
    private Button? _defaultButton;

    public PromptWindow()
    {
        InitializeComponent();
    }

    /// <summary>The value of the button that closed the dialog, or null when it was closed another way.</summary>
    public object? Result { get; private set; }

    public string InputText => _choice ? InputChoice.Text : Input.Text;

    private bool _choice;

    public static PromptWindow Create(Window? owner, string title, string message)
    {
        var window = new PromptWindow
        {
            Title = title,
            Owner = owner is { IsVisible: true } ? owner : null,
            WindowStartupLocation = owner is { IsVisible: true } ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        };
        window.Heading.Text = title;
        window.Message.Text = message;
        window.Message.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        return window;
    }

    /// <summary>
    /// Shows the text box, or with <paramref name="suggestions"/> an editable drop-down of them.
    /// <paramref name="validate"/> returns why the text can't be used, or null.
    /// </summary>
    public void ShowInput(string text, Func<string, string?>? validate, IReadOnlyList<string>? suggestions = null)
    {
        _validate = validate;
        _choice = suggestions is { Count: > 0 };
        if (_choice)
        {
            InputChoice.Visibility = Visibility.Visible;
            InputChoice.ItemsSource = suggestions;
            InputChoice.Text = text;
            Loaded += (_, _) => InputChoice.Focus();
            // Opened once the window has been sized and centred: opened sooner, the list stays where the window first was
            ContentRendered += (_, _) => Dispatcher.BeginInvoke(() => InputChoice.IsDropDownOpen = true, System.Windows.Threading.DispatcherPriority.ContextIdle);
        }
        else
        {
            Input.Visibility = Visibility.Visible;
            Input.Text = text;
            Input.SelectAll();
            Loaded += (_, _) => Input.Focus();
        }
        Validate();
    }

    private void OnChoiceChanged(object sender, SelectionChangedEventArgs e) => Validate();

    /// <summary>Adds a button. The default one is the accent button and answers Enter; the cancel one answers Escape.</summary>
    public void AddButton(string text, object result, bool isDefault = false, bool isCancel = false)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 96,
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = isDefault,
            IsCancel = isCancel,
        };
        if (isDefault && TryFindResource("AccentButtonStyle") is Style accent)
            button.Style = accent;
        button.Click += (_, _) =>
        {
            Result = result;
            DialogResult = !isCancel;
        };
        if (isDefault)
            _defaultButton = button;
        Buttons.Children.Add(button);
        Validate();
    }

    private void OnInputChanged(object sender, TextChangedEventArgs e) => Validate();

    private void Validate()
    {
        if (Input.Visibility != Visibility.Visible && InputChoice.Visibility != Visibility.Visible)
            return;
        // A pick from the list isn't in Text yet while SelectionChanged runs
        var text = _choice && InputChoice.SelectedItem is string picked && InputChoice.IsDropDownOpen ? picked : InputText;
        var problem = _validate?.Invoke(text);
        // An empty box only disables the button: no message for it
        var shown = string.IsNullOrWhiteSpace(text) ? null : problem;
        InputError.Text = shown ?? "";
        InputError.Visibility = shown is null ? Visibility.Collapsed : Visibility.Visible;
        if (_defaultButton is not null)
            _defaultButton.IsEnabled = problem is null;
    }
}
