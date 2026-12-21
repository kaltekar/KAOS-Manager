using Kaos.Core.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages.Thumbnails;

/// <summary>A label position and the words for it.</summary>
public sealed record LabelPositionOption(LabelPosition Value, string Text);

public sealed class ThumbnailsPageViewModel : PageViewModelBase
{
    public ThumbnailsPageViewModel(PageContext context) : base(context)
    {
        // Every setting shows in the preview, so any change draws it again
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Preview))
                OnPropertyChanged(nameof(Preview));
        };
    }

    /// <summary>A thumbnail drawn from the current (unsaved) settings, made again after each change.</summary>
    public ThumbnailPreview Preview => new(T);

    // Limits the model doesn't state (it only needs sizes of at least 1): wide enough for any screen
    public const int MaxSize = 20_000;

    public static IReadOnlyList<LabelPositionOption> LabelPositions { get; } =
    [
        new(LabelPosition.TopLeft, "Top left"),
        new(LabelPosition.TopRight, "Top right"),
        new(LabelPosition.BottomLeft, "Bottom left"),
        new(LabelPosition.BottomRight, "Bottom right"),
        new(LabelPosition.Center, "Center"),
    ];

    private ThumbnailSettings T => Profile.Thumbnails;

    private readonly SizeChain _sizeChain = new();
    private readonly SizeChain _minimumChain = new();

    // ## Appearance

    public int Opacity
    {
        get => T.Opacity;
        set => SetModel(T.Opacity, value, v => T.Opacity = v);
    }

    public RgbColor Background
    {
        get => T.Background;
        set => SetModel(T.Background, value, v => T.Background = v);
    }

    public bool AlwaysOnTop
    {
        get => T.AlwaysOnTop;
        set => SetModel(T.AlwaysOnTop, value, v => T.AlwaysOnTop = v);
    }

    public bool HideWhenEveUnfocused
    {
        get => T.HideWhenEveUnfocused;
        set => SetModel(T.HideWhenEveUnfocused, value, v => T.HideWhenEveUnfocused = v);
    }

    public bool PauseLivePreviews
    {
        get => T.PauseLivePreviews;
        set => SetModel(T.PauseLivePreviews, value, v => T.PauseLivePreviews = v);
    }

    // ## Label

    public bool LabelShow
    {
        get => T.Label.Show;
        set
        {
            if (SetModel(T.Label.Show, value, v => T.Label.Show = v))
                OnPropertyChanged(nameof(CanSetLabel));
        }
    }

    /// <summary>The label's other settings only matter while it's shown.</summary>
    public bool CanSetLabel => LabelShow;

    public string LabelFont
    {
        get => T.Label.Font;
        set => SetModel(T.Label.Font, value, v => T.Label.Font = v);
    }

    public int LabelSize
    {
        get => T.Label.Size;
        set => SetModel(T.Label.Size, value, v => T.Label.Size = v);
    }

    public RgbColor LabelColor
    {
        get => T.Label.Color;
        set => SetModel(T.Label.Color, value, v => T.Label.Color = v);
    }

    public LabelPosition LabelPosition
    {
        get => T.Label.Position;
        set => SetModel(T.Label.Position, value, v => T.Label.Position = v);
    }

    public int LabelMarginX
    {
        get => T.Label.Margin.X;
        set => SetModel(T.Label.Margin.X, value, v => T.Label.Margin = T.Label.Margin with { X = v });
    }

    public int LabelMarginY
    {
        get => T.Label.Margin.Y;
        set => SetModel(T.Label.Margin.Y, value, v => T.Label.Margin = T.Label.Margin with { Y = v });
    }

    // ## Borders

    public bool ActiveBorderShow
    {
        get => T.ActiveBorder.Show;
        set
        {
            if (SetModel(T.ActiveBorder.Show, value, v => T.ActiveBorder.Show = v))
                OnPropertyChanged(nameof(CanSetActiveBorder));
        }
    }

    public bool CanSetActiveBorder => ActiveBorderShow;

    public RgbColor ActiveBorderColor
    {
        get => T.ActiveBorder.Color;
        set => SetModel(T.ActiveBorder.Color, value, v => T.ActiveBorder.Color = v);
    }

    public int ActiveBorderThickness
    {
        get => T.ActiveBorder.Thickness;
        set => SetModel(T.ActiveBorder.Thickness, value, v => T.ActiveBorder.Thickness = v);
    }

    public bool InactiveBorderShow
    {
        get => T.InactiveBorder.Show;
        set
        {
            if (SetModel(T.InactiveBorder.Show, value, v => T.InactiveBorder.Show = v))
                OnPropertyChanged(nameof(CanSetInactiveBorder));
        }
    }

    public bool CanSetInactiveBorder => InactiveBorderShow;

    public RgbColor InactiveBorderColor
    {
        get => T.InactiveBorder.Color;
        set => SetModel(T.InactiveBorder.Color, value, v => T.InactiveBorder.Color = v);
    }

    public int InactiveBorderThickness
    {
        get => T.InactiveBorder.Thickness;
        set => SetModel(T.InactiveBorder.Thickness, value, v => T.InactiveBorder.Thickness = v);
    }

    // ## Size and new thumbnails

    public int NewX
    {
        get => T.NewThumbnail.X;
        set => SetModel(T.NewThumbnail.X, value, v => T.NewThumbnail = T.NewThumbnail with { X = v });
    }

    public int NewY
    {
        get => T.NewThumbnail.Y;
        set => SetModel(T.NewThumbnail.Y, value, v => T.NewThumbnail = T.NewThumbnail with { Y = v });
    }

    // With the chain on, typing one side of a size sets the other too (see SizeChain)

    public bool KeepProportions
    {
        get => T.KeepProportions;
        set
        {
            if (SetModel(T.KeepProportions, value, v => T.KeepProportions = v))
                ResetChains();
        }
    }

    /// <summary>The width of every thumbnail whose character has no size of its own.</summary>
    public int SizeWidth
    {
        get => T.Size.W;
        set
        {
            var height = T.KeepProportions ? _sizeChain.HeightFor(value, T.Size, 1, MaxSize) : T.Size.H;
            if (SetModel(T.Size.W, value, v => T.Size = new PixelSize(v, height)))
                OnPropertyChanged(nameof(SizeHeight));
        }
    }

    public int SizeHeight
    {
        get => T.Size.H;
        set
        {
            var width = T.KeepProportions ? _sizeChain.WidthFor(value, T.Size, 1, MaxSize) : T.Size.W;
            if (SetModel(T.Size.H, value, v => T.Size = new PixelSize(width, v)))
                OnPropertyChanged(nameof(SizeWidth));
        }
    }

    public int MinimumWidth
    {
        get => T.MinimumSize.W;
        set
        {
            var height = T.KeepProportions ? _minimumChain.HeightFor(value, T.MinimumSize, 1, MaxSize) : T.MinimumSize.H;
            if (SetModel(T.MinimumSize.W, value, v => T.MinimumSize = new PixelSize(v, height)))
                OnPropertyChanged(nameof(MinimumHeight));
        }
    }

    public int MinimumHeight
    {
        get => T.MinimumSize.H;
        set
        {
            var width = T.KeepProportions ? _minimumChain.WidthFor(value, T.MinimumSize, 1, MaxSize) : T.MinimumSize.W;
            if (SetModel(T.MinimumSize.H, value, v => T.MinimumSize = new PixelSize(width, v)))
                OnPropertyChanged(nameof(MinimumWidth));
        }
    }

    private void ResetChains()
    {
        _sizeChain.Reset();
        _minimumChain.Reset();
    }

    protected override void OnWorkingCopyReplaced(WorkingCopyReplacedEventArgs e)
    {
        ResetChains();
        base.OnWorkingCopyReplaced(e);
    }

    // The chain is shared with the Characters page, which can turn it on or off
    public override void OnNavigatedTo()
    {
        ResetChains();
        OnPropertyChanged(nameof(KeepProportions));
    }

    // ## Snapping

    public bool Snap
    {
        get => T.Snap;
        set
        {
            if (SetModel(T.Snap, value, v => T.Snap = v))
                OnPropertyChanged(nameof(CanSetSnapDistance));
        }
    }

    public bool CanSetSnapDistance => Snap;

    public int SnapDistance
    {
        get => T.SnapDistance;
        set => SetModel(T.SnapDistance, value, v => T.SnapDistance = v);
    }
}
