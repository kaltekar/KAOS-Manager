using System.Globalization;
using Kaos.Core.Settings;

namespace Kaos.Settings.Pages.Thumbnails;

/// <summary>
/// What the Thumbnails page's preview draws: a thumbnail as the engine would show it, from the thumbnail
/// settings at the shared size, scaled down to fit (never up). Made again after every change. Free of WPF types:
/// alignments and the label margin are strings the bindings convert.
/// </summary>
public sealed class ThumbnailPreview
{
    /// <summary>The largest a preview is drawn, in device-independent pixels.</summary>
    public const double MaxWidth = 280, MaxHeight = 180;

    public ThumbnailPreview(ThumbnailSettings t)
    {
        var w = Math.Max(1, t.Size.W);
        var h = Math.Max(1, t.Size.H);
        Scale = Math.Min(1, Math.Min(MaxWidth / w, MaxHeight / h));
        Width = w * Scale;
        Height = h * Scale;

        Background = t.Background;
        // The engine fades the thumbnail window (the preview and its background), not the label and borders
        BackgroundOpacity = Math.Clamp(t.Opacity, 0, 100) / 100.0;

        ActiveBorder = Border(t.ActiveBorder);
        InactiveBorder = Border(t.InactiveBorder);

        var label = t.Label;
        ShowLabel = label.Show;
        LabelFont = label.Font;
        LabelColor = label.Color;
        // Points to pixels at 96 dpi, then to the preview's scale
        LabelFontSize = Math.Max(1, label.Size * 96.0 / 72.0 * Scale);
        var mx = (label.Margin.X * Scale).ToString("0.##", CultureInfo.InvariantCulture);
        var my = (label.Margin.Y * Scale).ToString("0.##", CultureInfo.InvariantCulture);
        (LabelHorizontal, LabelVertical, LabelMargin) = label.Position switch
        {
            LabelPosition.TopRight => ("Right", "Top", $"0,{my},{mx},0"),
            LabelPosition.BottomLeft => ("Left", "Bottom", $"{mx},0,0,{my}"),
            LabelPosition.BottomRight => ("Right", "Bottom", $"0,0,{mx},{my}"),
            LabelPosition.Center => ("Center", "Center", "0"),
            _ => ("Left", "Top", $"{mx},{my},0,0"),
        };
    }

    public double Scale { get; }
    public double Width { get; }
    public double Height { get; }

    public RgbColor Background { get; }
    public double BackgroundOpacity { get; }

    public PreviewBorder ActiveBorder { get; }
    public PreviewBorder InactiveBorder { get; }

    public bool ShowLabel { get; }
    public string LabelFont { get; }
    public RgbColor LabelColor { get; }
    public double LabelFontSize { get; }

    /// <summary>"Left", "Right" or "Center".</summary>
    public string LabelHorizontal { get; }

    /// <summary>"Top", "Bottom" or "Center".</summary>
    public string LabelVertical { get; }

    /// <summary>The label's distance from the edges it sits against, as "left,top,right,bottom".</summary>
    public string LabelMargin { get; }

    private PreviewBorder Border(BorderSettings b) =>
        // A shown border is at least a pixel wide in the preview, so it doesn't vanish when scaled down
        b.Show ? new PreviewBorder(true, b.Color, Math.Max(1, b.Thickness * Scale)) : new PreviewBorder(false, b.Color, 0);
}

/// <summary>A border in the preview: whether it shows, its color and its scaled thickness.</summary>
public sealed record PreviewBorder(bool Show, RgbColor Color, double Thickness);
