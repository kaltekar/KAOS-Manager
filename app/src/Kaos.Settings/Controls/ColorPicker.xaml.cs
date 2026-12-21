using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Kaos.Core.Settings;

namespace Kaos.Settings.Controls;

/// <summary>
/// Picks an <see cref="RgbColor"/>: a preview button opening swatches, recent colors and the system color
/// dialog, plus a #RRGGBB text box. Bind <see cref="Color"/> two-way to an RgbColor property, or to an
/// RgbColor? property with <see cref="AllowDefault"/> set, where null means "use the default"
/// (<see cref="DefaultColor"/> is then shown as the preview).
/// </summary>
public partial class ColorPicker : UserControl
{
    private const int MaxRecent = 9;

    public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
        nameof(Color), typeof(RgbColor?), typeof(ColorPicker),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorPicker)d).UpdateDisplay()));

    public static readonly DependencyProperty AllowDefaultProperty = DependencyProperty.Register(
        nameof(AllowDefault), typeof(bool), typeof(ColorPicker), new PropertyMetadata(false, (d, _) => ((ColorPicker)d).UpdateDisplay()));

    public static readonly DependencyProperty DefaultColorProperty = DependencyProperty.Register(
        nameof(DefaultColor), typeof(RgbColor?), typeof(ColorPicker), new PropertyMetadata(null, (d, _) => ((ColorPicker)d).UpdateDisplay()));

    /// <summary>Colors picked in this session, newest first, shared by every picker.</summary>
    private static readonly ObservableCollection<RgbColor> Recent = [];

    // The system dialog's 16 custom colors, kept for the session
    private static readonly uint[] CustomColors = new uint[16];

    private static readonly RgbColor[] Palette =
    [
        .. new[]
        {
            "#FFFFFF", "#C8C8C8", "#8A8A8A", "#57504E", "#2B2B2B", "#000000", "#FAC57A", "#E36A0D", "#FF4040",
            "#FF8C00", "#FFD700", "#ADFF2F", "#32CD32", "#00C896", "#00FFFF", "#1E90FF", "#4060FF", "#8A2BE2",
            "#C040FF", "#FF40C0", "#FF69B4", "#A0522D", "#808000", "#008080", "#4682B4", "#708090", "#B0C4DE",
        }.Select(RgbColor.Parse),
    ];

    private bool _updatingText;

    public ColorPicker()
    {
        InitializeComponent();
        PaletteList.ItemsSource = Palette;
        RecentList.ItemsSource = Recent;
        Recent.CollectionChanged += OnRecentChanged;
        Unloaded += (_, _) => Recent.CollectionChanged -= OnRecentChanged;
        Loaded += (_, _) =>
        {
            Recent.CollectionChanged -= OnRecentChanged;
            Recent.CollectionChanged += OnRecentChanged;
            UpdateRecentVisibility();
        };
        UpdateDisplay();
    }

    /// <summary>The color; null means the default (only with <see cref="AllowDefault"/>).</summary>
    public RgbColor? Color
    {
        get => (RgbColor?)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    /// <summary>Offers "Use the default" and accepts an empty text box, both setting <see cref="Color"/> to null.</summary>
    public bool AllowDefault
    {
        get => (bool)GetValue(AllowDefaultProperty);
        set => SetValue(AllowDefaultProperty, value);
    }

    /// <summary>The color used while <see cref="Color"/> is null, shown in the preview.</summary>
    public RgbColor? DefaultColor
    {
        get => (RgbColor?)GetValue(DefaultColorProperty);
        set => SetValue(DefaultColorProperty, value);
    }

    private void Pick(RgbColor? color, bool remember)
    {
        if (color is null && !AllowDefault)
            return;
        Color = color;
        if (remember && color is { } c)
            Remember(c);
    }

    private static void Remember(RgbColor color)
    {
        var index = Recent.IndexOf(color);
        if (index == 0)
            return;
        if (index > 0)
            Recent.RemoveAt(index);
        Recent.Insert(0, color);
        while (Recent.Count > MaxRecent)
            Recent.RemoveAt(Recent.Count - 1);
    }

    private void UpdateDisplay()
    {
        var shown = Color ?? DefaultColor;
        Preview.Background = shown is { } c ? RgbColorToBrushConverter.ToBrush(c) : null;
        DefaultButton.Visibility = AllowDefault ? Visibility.Visible : Visibility.Collapsed;

        // Leave the text alone while it already says this color, so typing isn't disturbed
        if (RgbColor.TryParse(HexBox.Text, out var typed) && typed == Color || Color is null && HexBox.Text.Length == 0)
        {
            ShowTextError(null);
            return;
        }
        _updatingText = true;
        HexBox.Text = Color?.ToString() ?? "";
        _updatingText = false;
        ShowTextError(null);
    }

    private void OnHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText)
            return;
        var text = HexBox.Text.Trim();
        if (text.Length == 0 && AllowDefault)
        {
            Pick(null, remember: false);
            ShowTextError(null);
        }
        else if (RgbColor.TryParse(text, out var color))
        {
            Pick(color, remember: false);
            ShowTextError(null);
        }
        else
        {
            // A shorter entry is completed when it's finished (Enter or leaving the box), so it isn't an error yet
            ShowTextError(TryParseTyped(text, out _) ? null : FormatHint);
        }
    }

    private const string FormatHint = "Use #RRGGBB, for example #FAC57A. Esc puts the color back.";

    /// <summary>
    /// What a finished entry in the text box means: one to six hex digits, with or without the #, ignoring
    /// case. Three digits are #RGB shorthand, each doubled (#F80 is #FF8800); other short entries are filled
    /// with zeros on the right (FF is #FF0000, 00FF is #00FF00).
    /// </summary>
    internal static bool TryParseTyped(string? text, out RgbColor color)
    {
        color = default;
        var s = (text ?? "").Trim();
        if (s.StartsWith('#'))
            s = s[1..];
        if (s.Length is 0 or > 6 || !s.All(Uri.IsHexDigit))
            return false;
        s = s.Length == 3 ? string.Concat(s.Select(c => new string(c, 2))) : s.PadRight(6, '0');
        return RgbColor.TryParse(s, out color);
    }

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            CommitText();
        else if (e.Key == Key.Escape)
            RevertText();
    }

    private void OnHexLostFocus(object sender, KeyboardFocusChangedEventArgs e) => CommitText();

    /// <summary>
    /// A finished entry: a valid color is used and goes into the recent colors; empty means the default where
    /// that's allowed. Anything else stays in the box, outlined, so it can be corrected (Esc puts the color back).
    /// </summary>
    private void CommitText()
    {
        var text = HexBox.Text.Trim();
        if (text.Length == 0)
        {
            if (AllowDefault)
                ShowTextError(null);
            else
                RevertText();
        }
        else if (TryParseTyped(text, out var color))
        {
            Pick(color, remember: true);
            _updatingText = true;
            HexBox.Text = color.ToString();
            _updatingText = false;
            ShowTextError(null);
        }
        else
        {
            ShowTextError(FormatHint);
        }
    }

    private void RevertText()
    {
        _updatingText = true;
        HexBox.Text = Color?.ToString() ?? "";
        _updatingText = false;
        ShowTextError(null);
    }

    private void ShowTextError(string? error)
    {
        HexBox.ToolTip = error ?? (AllowDefault ? "A color as #RRGGBB. Leave it empty to use the default." : "A color as #RRGGBB.");
        if (error is null)
            HexBox.ClearValue(BorderBrushProperty);
        else
            HexBox.SetResourceReference(BorderBrushProperty, "SystemFillColorCriticalBrush");
    }

    private void OnSwatchClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RgbColor color })
        {
            Pick(color, remember: true);
            Flyout.IsOpen = false;
        }
    }

    private void OnDefaultClick(object sender, RoutedEventArgs e)
    {
        Pick(null, remember: false);
        Flyout.IsOpen = false;
    }

    private void OnMoreColorsClick(object sender, RoutedEventArgs e)
    {
        Flyout.IsOpen = false;
        var owner = Window.GetWindow(this) is { } window ? new WindowInteropHelper(window).Handle : 0;
        if (ShowColorDialog(owner, Color ?? DefaultColor ?? new RgbColor(255, 255, 255)) is { } picked)
            Pick(picked, remember: true);
    }

    private void OnRecentChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateRecentVisibility();

    private void UpdateRecentVisibility() => RecentPanel.Visibility = Recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    // ## The system color dialog

    private const uint CcRgbInit = 0x1, CcFullOpen = 0x2, CcAnyColor = 0x100;

    [StructLayout(LayoutKind.Sequential)]
    private struct ChooseColorStruct
    {
        public uint Size;
        public nint Owner;
        public nint Instance;
        public uint Result;
        public nint CustomColors;
        public uint Flags;
        public nint CustomData;
        public nint Hook;
        public nint TemplateName;
    }

    [LibraryImport("comdlg32.dll", EntryPoint = "ChooseColorW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ChooseColor(ref ChooseColorStruct choose);

    /// <summary>Shows the Windows color dialog; the chosen color, or null when cancelled.</summary>
    private static unsafe RgbColor? ShowColorDialog(nint owner, RgbColor initial)
    {
        fixed (uint* custom = CustomColors)
        {
            var choose = new ChooseColorStruct
            {
                Size = (uint)Marshal.SizeOf<ChooseColorStruct>(),
                Owner = owner,
                Result = initial.ColorRef,
                CustomColors = (nint)custom,
                Flags = CcRgbInit | CcFullOpen | CcAnyColor,
            };
            if (!ChooseColor(ref choose))
                return null;
            var c = choose.Result;
            return new RgbColor((byte)c, (byte)(c >> 8), (byte)(c >> 16));
        }
    }
}
