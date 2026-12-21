using System.ComponentModel;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Protocol;
using Kaos.Settings.Editing;
using Kaos.Settings.Pages;
using Kaos.Settings.Services;

namespace Kaos.Settings.Shell;

/// <summary>A page in the navigation list; its view is made the first time it's shown and then kept.</summary>
public sealed class PageItem(PageInfo info, PageContext context)
{
    private UserControl? _view;

    public PageInfo Info { get; } = info;
    public string Title => Info.Title;
    public string Glyph => Info.Glyph;

    public UserControl View => _view ??= Create();

    /// <summary>The page's title: what UI Automation (screen readers, UI tests) reads for the navigation item.</summary>
    public override string ToString() => Title;

    private UserControl Create()
    {
        try
        {
            return Info.Create(context);
        }
        catch (Exception e)
        {
            // A broken page must not take the window (and its unsaved changes) with it
            AppLog.Error($"The {Info.Title} page could not be shown.", e);
            return new UserControl
            {
                Content = new TextBlock
                {
                    Margin = new System.Windows.Thickness(32),
                    TextWrapping = System.Windows.TextWrapping.Wrap,
                    Text = $"The {Info.Title} page could not be shown: {e.Message}",
                },
            };
        }
    }
}

/// <summary>The main window: navigation, the active profile, engine status, layout buttons, problems, Save and Cancel.</summary>
public sealed class ShellViewModel : ObservableObject
{
    public const string NotRunningToolTip = "Changes are saved to the files and used when the engine starts.";

    /// <summary>How often the window asks the engine whether the layouts moved (client windows moved by hand raise no event).</summary>
    public static readonly TimeSpan LayoutPollInterval = TimeSpan.FromSeconds(2);

    private PageItem? _selectedPage;

    public ShellViewModel(PageContext context)
    {
        Context = context;
        Pages = PageInfo.All.Select(p => new PageItem(p, context)).ToArray();
        ThumbnailLayout = new LayoutButtonsViewModel(context, LayoutTarget.Thumbnails);
        ClientLayout = new LayoutButtonsViewModel(context, LayoutTarget.Clients);
        Engine.PropertyChanged += OnEnginePropertyChanged;
    }

    public PageContext Context { get; }
    public EditingSession Session => Context.Session;
    public IEngineConnection Engine => Context.Engine;

    public string WindowTitle => Context.Options.IsTestInstance ? "KAOS Manager settings (test)" : "KAOS Manager settings";

    public string? TestFolderText => Context.Options.IsTestInstance ? "Test settings: " + Context.Store.Root : null;

    public IReadOnlyList<PageItem> Pages { get; }

    /// <summary>Save and Revert for the thumbnail positions.</summary>
    public LayoutButtonsViewModel ThumbnailLayout { get; }

    /// <summary>Save and Revert for the client window positions.</summary>
    public LayoutButtonsViewModel ClientLayout { get; }

    /// <summary>The window's timer: asks the engine whether either layout moved.</summary>
    public Task PollLayoutsAsync() => Task.WhenAll(ThumbnailLayout.PollAsync(), ClientLayout.PollAsync());

    public PageItem? SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (value is null || !SetProperty(ref _selectedPage, value))
                return;
            OnPropertyChanged(nameof(CurrentView));
            if (value.View.DataContext is PageViewModelBase page)
                page.OnNavigatedTo();
        }
    }

    public UserControl? CurrentView => SelectedPage?.View;

    /// <summary>The engine status's tooltip: what not running means for saving; null while it runs.</summary>
    public string? EngineToolTip => Engine.IsConnected ? null : NotRunningToolTip;

    /// <summary>Shows a page by its key; false when there's no such page.</summary>
    public bool Navigate(string key)
    {
        var page = Pages.FirstOrDefault(p => string.Equals(p.Info.Key, key, StringComparison.OrdinalIgnoreCase));
        if (page is null)
            return false;
        SelectedPage = page;
        return true;
    }

    public Task<bool> SaveAsync() => Session.SaveAsync();

    public void Discard() => Session.Discard();

    private void OnEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IEngineConnection.IsConnected))
            OnPropertyChanged(nameof(EngineToolTip));
    }
}
