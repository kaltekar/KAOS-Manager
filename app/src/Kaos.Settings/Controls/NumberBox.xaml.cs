using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kaos.Settings.Controls;

/// <summary>
/// A whole number between <see cref="Minimum"/> and <see cref="Maximum"/> in a plain text box: typed, or
/// stepped by <see cref="Step"/> with the Up and Down keys or the mouse wheel while the box has the focus
/// (the wheel scrolls the page as usual otherwise). Bind <see cref="Value"/> two-way to an int. A number in range is
/// passed on as it's typed; one out of range is shown in red and set to the nearest limit when the box
/// loses focus or Enter is pressed.
/// </summary>
public partial class NumberBox : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(int), typeof(NumberBox),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((NumberBox)d).ShowValue()));

    public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(
        nameof(Minimum), typeof(int), typeof(NumberBox), new PropertyMetadata(0, (d, _) => ((NumberBox)d).UpdateToolTip()));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(int), typeof(NumberBox), new PropertyMetadata(int.MaxValue, (d, _) => ((NumberBox)d).UpdateToolTip()));

    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(
        nameof(Step), typeof(int), typeof(NumberBox), new PropertyMetadata(1));

    /// <summary>A unit shown after the box: "ms", "px", "%".</summary>
    public static readonly DependencyProperty SuffixProperty = DependencyProperty.Register(
        nameof(Suffix), typeof(string), typeof(NumberBox), new PropertyMetadata(null, (d, e) => ((NumberBox)d).SuffixText.Text = e.NewValue as string ?? ""));

    private bool _updatingText;

    public NumberBox()
    {
        InitializeComponent();
        ShowValue();
        UpdateToolTip();
    }

    public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public int Minimum { get => (int)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public int Maximum { get => (int)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public int Step { get => (int)GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public string? Suffix { get => (string?)GetValue(SuffixProperty); set => SetValue(SuffixProperty, value); }

    private void ShowValue()
    {
        if (int.TryParse(InputBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var shown) && shown == Value)
            return; // already says it; don't move the caret
        _updatingText = true;
        InputBox.Text = Value.ToString(CultureInfo.CurrentCulture);
        _updatingText = false;
        ShowError(false);
    }

    private void UpdateToolTip()
    {
        InputBox.ToolTip = Maximum == int.MaxValue ? $"At least {Minimum}" : $"From {Minimum} to {Maximum}";
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText)
            return;
        var ok = int.TryParse(InputBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number)
            && number >= Minimum && number <= Maximum;
        ShowError(!ok);
        if (ok)
            Value = number;
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e) => Commit();

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Commit();
                break;
            case Key.Escape:
                ShowValue(true);
                break;
            case Key.Up:
                StepBy(1);
                e.Handled = true;
                break;
            case Key.Down:
                StepBy(-1);
                e.Handled = true;
                break;
        }
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!InputBox.IsKeyboardFocusWithin || e.Delta == 0)
            return;
        StepBy(Math.Sign(e.Delta));
        e.Handled = true;
    }

    private void StepBy(int direction)
    {
        Commit();
        var next = (long)Value + (long)direction * Math.Max(1, Step);
        Value = (int)Math.Clamp(next, Minimum, Maximum);
        ShowValue(true);
    }

    /// <summary>Out of range goes to the nearest limit; text that isn't a number goes back to the value.</summary>
    private void Commit()
    {
        if (long.TryParse(InputBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number))
            Value = (int)Math.Clamp(number, Minimum, Maximum);
        ShowValue(true);
    }

    private void ShowValue(bool force)
    {
        if (force)
        {
            _updatingText = true;
            InputBox.Text = Value.ToString(CultureInfo.CurrentCulture);
            _updatingText = false;
            ShowError(false);
        }
        else
        {
            ShowValue();
        }
    }

    private void ShowError(bool error)
    {
        if (error)
            InputBox.SetResourceReference(BorderBrushProperty, "SystemFillColorCriticalBrush");
        else
            InputBox.ClearValue(BorderBrushProperty);
    }
}
