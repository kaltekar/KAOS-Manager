using System.Windows;
using System.Windows.Controls;

namespace Kaos.Settings.Controls;

/// <summary>
/// One setting in the Windows 11 style: a header and an optional description on the left, the control
/// (the content) on the right. Its look is in Themes/Styles.xaml.
/// <code>
/// &lt;controls:SettingRow Header="Opacity" Description="How see-through thumbnails are."&gt;
///     &lt;controls:NumberBox Value="{Binding Opacity}" Minimum="0" Maximum="100" /&gt;
/// &lt;/controls:SettingRow&gt;
/// </code>
/// </summary>
public class SettingRow : HeaderedContentControl
{
    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingRow), new PropertyMetadata(null));

    /// <summary>A Segoe Fluent Icons glyph shown before the header, or null for none.</summary>
    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SettingRow), new PropertyMetadata(null));

    static SettingRow()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SettingRow), new FrameworkPropertyMetadata(typeof(SettingRow)));
    }

    public string? Description
    {
        get => (string?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }
}
