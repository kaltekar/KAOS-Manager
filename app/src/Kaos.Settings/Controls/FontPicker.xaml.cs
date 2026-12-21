using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Kaos.Settings.Controls;

/// <summary>
/// A font family name, typed or picked from the installed fonts with search. The list is the GDI fonts,
/// the same ones the engine draws thumbnail labels with. Bind <see cref="FontName"/> two-way to a string;
/// it changes as you type, and a name that isn't installed shows a warning.
/// </summary>
public partial class FontPicker : UserControl
{
    public static readonly DependencyProperty FontNameProperty = DependencyProperty.Register(
        nameof(FontName), typeof(string), typeof(FontPicker),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((FontPicker)d).OnFontNameChanged()));

    private static IReadOnlyList<string>? s_installed;
    private bool _updatingText;

    public FontPicker()
    {
        InitializeComponent();
    }

    public string FontName
    {
        get => (string)GetValue(FontNameProperty);
        set => SetValue(FontNameProperty, value);
    }

    /// <summary>The installed font families, sorted, read once per session.</summary>
    public static IReadOnlyList<string> InstalledFonts => s_installed ??= ReadInstalledFonts();

    private void OnFontNameChanged()
    {
        if (!string.Equals(NameBox.Text, FontName, StringComparison.Ordinal))
        {
            _updatingText = true;
            NameBox.Text = FontName ?? "";
            _updatingText = false;
        }
        UpdateMissing();
    }

    private void UpdateMissing()
    {
        var name = NameBox.Text.Trim();
        var installed = name.Length == 0 || InstalledFonts.Contains(name, StringComparer.OrdinalIgnoreCase);
        MissingIcon.Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingText)
            return;
        FontName = NameBox.Text.Trim();
        Filter(NameBox.Text.Trim());
        if (NameBox.IsKeyboardFocused && !Flyout.IsOpen)
            Flyout.IsOpen = true;
        UpdateMissing();
    }

    private void OnOpened(object sender, RoutedEventArgs e)
    {
        // Opened with the button: show every font, with the current one selected
        if (!NameBox.IsKeyboardFocused)
            Filter("");
        SelectCurrent();
    }

    private void OnFlyoutClosed(object? sender, EventArgs e) => UpdateMissing();

    private void Filter(string search)
    {
        var matches = search.Length == 0
            ? InstalledFonts
            : InstalledFonts.Where(f => f.Contains(search, StringComparison.OrdinalIgnoreCase)).ToArray();
        FontList.ItemsSource = matches;
        NoMatch.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectCurrent();
    }

    private void SelectCurrent()
    {
        if (FontList.ItemsSource is not IReadOnlyList<string> items)
            return;
        var name = NameBox.Text.Trim();
        var match = items.FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase));
        FontList.SelectedItem = match;
        if (match is not null)
            FontList.ScrollIntoView(match);
    }

    private void Accept(string font)
    {
        _updatingText = true;
        NameBox.Text = font;
        _updatingText = false;
        FontName = font;
        Flyout.IsOpen = false;
        UpdateMissing();
        NameBox.Focus();
        NameBox.CaretIndex = NameBox.Text.Length;
    }

    private void OnTextKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                if (!Flyout.IsOpen)
                {
                    Filter(NameBox.Text.Trim());
                    Flyout.IsOpen = true;
                }
                var count = FontList.Items.Count;
                if (count > 0)
                {
                    var index = FontList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                    FontList.SelectedIndex = Math.Clamp(index, 0, count - 1);
                    FontList.ScrollIntoView(FontList.SelectedItem);
                }
                e.Handled = true;
                break;
            case Key.Enter when Flyout.IsOpen:
                if (FontList.SelectedItem is string selected)
                    Accept(selected);
                else
                    Flyout.IsOpen = false;
                e.Handled = true;
                break;
            case Key.Escape when Flyout.IsOpen:
                Flyout.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    private void OnTextLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Focus moving into the list keeps it open
        if (e.NewFocus is DependencyObject target && FontList.IsAncestorOf(target))
            return;
        Flyout.IsOpen = false;
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: string font })
            Accept(font);
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && FontList.SelectedItem is string font)
        {
            Accept(font);
            e.Handled = true;
        }
    }

    // ## Installed fonts, through GDI as the engine uses them

    private const byte DefaultCharset = 1;

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct LogFont
    {
        public int Height, Width, Escapement, Orientation, Weight;
        public byte Italic, Underline, StrikeOut, CharSet, OutPrecision, ClipPrecision, Quality, PitchAndFamily;
        public fixed char FaceName[32];
    }

    [ThreadStatic]
    private static HashSet<string>? t_collecting;

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint hwnd, nint dc);

    [LibraryImport("gdi32.dll", EntryPoint = "EnumFontFamiliesExW")]
    private static unsafe partial int EnumFontFamiliesEx(nint dc, LogFont* font, delegate* unmanaged<LogFont*, nint, uint, nint, int> callback, nint param, uint flags);

    [UnmanagedCallersOnly]
    private static unsafe int OnFont(LogFont* font, nint metrics, uint type, nint param)
    {
        var name = new string(font->FaceName);
        // "@" names are the vertical versions of East Asian fonts
        if (name.Length > 0 && name[0] != '@')
            t_collecting?.Add(name);
        return 1;
    }

    private static unsafe List<string> ReadInstalledFonts()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dc = GetDC(0);
        try
        {
            t_collecting = names;
            var font = new LogFont { CharSet = DefaultCharset };
            EnumFontFamiliesEx(dc, &font, &OnFont, 0, 0);
        }
        finally
        {
            t_collecting = null;
            ReleaseDC(0, dc);
        }
        return names.Order(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
