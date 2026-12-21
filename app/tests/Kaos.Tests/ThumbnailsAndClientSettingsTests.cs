using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;
using Kaos.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Pages.Profiles;
using Kaos.Settings.Pages.Thumbnails;
using Kaos.Settings.Services;
using Kaos.Settings.Shell;

namespace Kaos.Tests;

public sealed class ThumbnailsAndClientSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "KaosTests-" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;
    private readonly Engine _engine = new();
    private readonly EditingSession _session;
    private readonly PageContext _context;

    public ThumbnailsAndClientSettingsTests()
    {
        _store = new SettingsStore(_root);
        _store.SaveProfile("Mining", new Profile());
        _store.SaveProfile("Pvp", new Profile());
        _store.SaveApp(new AppSettings { LastProfile = "Mining" });
        var prompts = new Prompts();
        _session = new EditingSession(_store, _engine, prompts, "Mining");
        _context = new PageContext(_session, _engine, prompts, _store, new AppOptions(_root, null), _ => { });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ## Thumbnails

    [Fact]
    public void Changing_a_thumbnail_setting_lands_in_the_working_copy_and_marks_it_dirty()
    {
        var page = new ThumbnailsPageViewModel(_context);
        Assert.False(_session.IsDirty);

        page.Opacity = 55;
        page.Background = RgbColor.Parse("#102030");
        page.LabelFont = "Segoe UI";
        page.LabelSize = 20;
        page.LabelPosition = LabelPosition.BottomRight;
        page.LabelMarginX = 7;
        page.LabelMarginY = 9;
        page.ActiveBorderThickness = 6;
        page.InactiveBorderColor = RgbColor.Parse("#AABBCC");
        page.NewX = -5;
        page.SizeHeight = 99;
        page.MinimumWidth = 12;
        page.SnapDistance = 40;

        var t = _session.Profile.Thumbnails;
        Assert.True(_session.IsDirty);
        Assert.Equal(55, t.Opacity);
        Assert.Equal(RgbColor.Parse("#102030"), t.Background);
        Assert.Equal("Segoe UI", t.Label.Font);
        Assert.Equal(20, t.Label.Size);
        Assert.Equal(LabelPosition.BottomRight, t.Label.Position);
        Assert.Equal(new PixelPoint(7, 9), t.Label.Margin);
        Assert.Equal(6, t.ActiveBorder.Thickness);
        Assert.Equal(RgbColor.Parse("#AABBCC"), t.InactiveBorder.Color);
        Assert.Equal(-5, t.NewThumbnail.X);
        Assert.Equal(99, t.Size.H);
        Assert.Equal(12, t.MinimumSize.W);
        Assert.Equal(40, t.SnapDistance);
    }

    [Fact]
    public void Changing_a_value_back_clears_the_dirty_state()
    {
        var page = new ThumbnailsPageViewModel(_context);
        var original = page.Opacity;

        page.Opacity = original - 10;
        Assert.True(_session.IsDirty);
        page.Opacity = original;

        Assert.False(_session.IsDirty);
    }

    [Fact]
    public void Setting_the_same_value_changes_nothing()
    {
        var page = new ThumbnailsPageViewModel(_context);
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        page.Opacity = page.Opacity;

        Assert.Empty(raised);
        Assert.False(_session.IsDirty);
    }

    [Fact]
    public void The_size_chains_keep_each_pairs_shape_while_typing()
    {
        var page = new ThumbnailsPageViewModel(_context);
        page.SizeWidth = 250;
        page.SizeHeight = 140;
        page.MinimumWidth = 50;
        page.MinimumHeight = 50;

        page.KeepProportions = true;
        Assert.True(_session.Profile.Thumbnails.KeepProportions);
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // Digit by digit: the shape from when the chain went on, not the last rounded one
        page.SizeWidth = 5;
        Assert.Equal(3, page.SizeHeight); // 2.8
        page.SizeWidth = 50;
        page.SizeWidth = 500;
        Assert.Equal(new PixelSize(500, 280), _session.Profile.Thumbnails.Size);
        Assert.Contains(nameof(ThumbnailsPageViewModel.SizeHeight), raised);
        page.SizeHeight = 70;
        Assert.Equal(125, page.SizeWidth);

        // The minimum size has its own shape
        page.MinimumHeight = 80;
        Assert.Equal(new PixelSize(80, 80), _session.Profile.Thumbnails.MinimumSize);

        // Off: each side on its own
        page.KeepProportions = false;
        page.SizeWidth = 300;
        Assert.Equal(70, page.SizeHeight);
    }

    [Fact]
    public void Turning_the_chain_on_takes_the_shape_the_pair_has_then()
    {
        var page = new ThumbnailsPageViewModel(_context);
        page.KeepProportions = true;
        page.SizeWidth = 500; // 250 x 140 when turned on
        Assert.Equal(280, page.SizeHeight);

        page.KeepProportions = false;
        page.SizeHeight = 100;
        page.KeepProportions = true;
        page.SizeWidth = 250; // now 500 x 100
        Assert.Equal(50, page.SizeHeight);
    }

    [Fact]
    public void Size_chain_follows_with_rounding_and_limits()
    {
        Assert.Equal(3, SizeChain.Follow(5, 250, 140, 1, 20_000));   // 2.8
        Assert.Equal(2, SizeChain.Follow(3, 200, 100, 1, 20_000));   // 1.5 rounds up
        Assert.Equal(1, SizeChain.Follow(1, 200, 100, 1, 20_000));   // 0.5 rounds up, and never under the minimum
        Assert.Equal(1, SizeChain.Follow(1, 1000, 1, 1, 20_000));
        Assert.Equal(20_000, SizeChain.Follow(20_000, 1, 16, 1, 20_000));
        Assert.Equal(90, SizeChain.Follow(5, 0, 90, 1, 20_000));     // no shape to follow: the other side stays

        var chain = new SizeChain();
        Assert.Equal(90, chain.HeightFor(160, new PixelSize(160, 90), 1, 100));
        Assert.Equal(100, chain.HeightFor(320, new PixelSize(999, 999), 1, 100)); // the first shape is kept, up to the maximum
        Assert.Equal(160, chain.WidthFor(90, new PixelSize(1, 1), 1, 1000));
        chain.Reset();
        Assert.Equal(10, chain.WidthFor(10, new PixelSize(1, 1), 1, 1000));
    }

    [Fact]
    public void Keep_proportions_is_saved_with_the_profile()
    {
        var profile = new Profile { Thumbnails = { KeepProportions = true } };
        var json = SettingsJson.Serialize(profile);
        Assert.Contains("\"keepProportions\": true", json);
        Assert.True(SettingsJson.DeserializeProfile(json).Thumbnails.KeepProportions);
        // Files without it: off
        Assert.False(SettingsJson.DeserializeProfile("""{ "schema": 2, "thumbnails": { "opacity": 50 } }""").Thumbnails.KeepProportions);
    }

    [Fact]
    public void Replacing_the_working_copy_refreshes_the_page()
    {
        var page = new ThumbnailsPageViewModel(_context);
        page.Opacity = 33;
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _session.Discard();

        Assert.Contains(string.Empty, raised);
        Assert.Equal(new ThumbnailSettings().Opacity, page.Opacity);
    }

    [Fact]
    public async Task Opening_another_profile_shows_its_values()
    {
        var other = new Profile();
        other.Thumbnails.Opacity = 12;
        other.Thumbnails.Label.Show = false;
        _store.SaveProfile("Pvp", other);
        var page = new ThumbnailsPageViewModel(_context);

        await _session.OpenProfileAsync("Pvp");

        Assert.Equal(12, page.Opacity);
        Assert.False(page.LabelShow);
        Assert.False(page.CanSetLabel);
    }

    [Fact]
    public void Dependent_settings_follow_their_switches()
    {
        var page = new ThumbnailsPageViewModel(_context);

        page.LabelShow = false;
        page.ActiveBorderShow = false;
        page.InactiveBorderShow = false;
        page.Snap = false;
        Assert.False(page.CanSetLabel);
        Assert.False(page.CanSetActiveBorder);
        Assert.False(page.CanSetInactiveBorder);
        Assert.False(page.CanSetSnapDistance);

        page.LabelShow = true;
        page.ActiveBorderShow = true;
        page.InactiveBorderShow = true;
        page.Snap = true;
        Assert.True(page.CanSetLabel);
        Assert.True(page.CanSetActiveBorder);
        Assert.True(page.CanSetInactiveBorder);
        Assert.True(page.CanSetSnapDistance);
    }

    [Fact]
    public void The_changed_enabled_state_is_announced()
    {
        var page = new ThumbnailsPageViewModel(_context);
        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        page.Snap = !page.Snap;

        Assert.Contains(nameof(ThumbnailsPageViewModel.CanSetSnapDistance), raised);
    }

    [Fact]
    public void The_list_of_label_positions_is_complete()
    {
        Assert.Equal(Enum.GetValues<LabelPosition>(), ThumbnailsPageViewModel.LabelPositions.Select(p => p.Value));
    }

    // ## Preview

    [Fact]
    public void The_preview_follows_every_change_live()
    {
        var page = new ThumbnailsPageViewModel(_context);
        var announced = 0;
        page.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ThumbnailsPageViewModel.Preview))
                announced++;
        };

        page.Opacity = 40;
        page.ActiveBorderThickness = 7;
        page.LabelColor = RgbColor.Parse("#123456");

        Assert.Equal(3, announced);
        var preview = page.Preview;
        Assert.Equal(0.4, preview.BackgroundOpacity, 3);
        Assert.Equal(7, preview.ActiveBorder.Thickness, 3);
        Assert.Equal(RgbColor.Parse("#123456"), preview.LabelColor);
    }

    [Fact]
    public void The_preview_has_the_thumbnail_size_scaled_down_to_fit()
    {
        var t = new ThumbnailSettings { Size = new PixelSize(200, 100) };
        var small = new ThumbnailPreview(t);
        Assert.Equal((200.0, 100.0, 1.0), (small.Width, small.Height, small.Scale));

        t.Size = new PixelSize(560, 180);
        t.Label.Size = 12;
        t.Label.Margin = new PixelPoint(20, 10);
        t.ActiveBorder = new BorderSettings { Show = true, Color = RgbColor.Parse("#FF0000"), Thickness = 1 };
        t.InactiveBorder.Show = false;
        var big = new ThumbnailPreview(t);
        Assert.Equal(0.5, big.Scale, 3);
        Assert.Equal((280.0, 90.0), (big.Width, big.Height));
        Assert.Equal(8, big.LabelFontSize, 3); // 12 pt is 16 px, at half size
        Assert.Equal("10,5,0,0", big.LabelMargin);
        Assert.Equal(1, big.ActiveBorder.Thickness); // never thinner than a pixel
        Assert.False(big.InactiveBorder.Show);
    }

    [Theory]
    [InlineData(LabelPosition.TopLeft, "Left", "Top", "15,5,0,0")]
    [InlineData(LabelPosition.TopRight, "Right", "Top", "0,5,15,0")]
    [InlineData(LabelPosition.BottomLeft, "Left", "Bottom", "15,0,0,5")]
    [InlineData(LabelPosition.BottomRight, "Right", "Bottom", "0,0,15,5")]
    [InlineData(LabelPosition.Center, "Center", "Center", "0")]
    public void The_preview_label_sits_where_the_engine_draws_it(LabelPosition position, string horizontal, string vertical, string margin)
    {
        var t = new ThumbnailSettings { Size = new PixelSize(250, 140) };
        t.Label.Position = position;

        var preview = new ThumbnailPreview(t);

        Assert.Equal((horizontal, vertical, margin), (preview.LabelHorizontal, preview.LabelVertical, preview.LabelMargin));
    }

    // ## Clients

    [Fact]
    public void Hide_active_clients_thumbnail_is_a_profile_thumbnail_setting()
    {
        var page = new ClientSettingsViewModel(_context);
        Assert.False(page.HideActiveThumbnail);

        page.HideActiveThumbnail = true;

        Assert.True(_session.Profile.Thumbnails.HideActive);
        Assert.True(_session.IsDirty);
        page.HideActiveThumbnail = false;
        Assert.False(_session.IsDirty);
    }

    [Fact]
    public void Changing_a_client_setting_lands_in_the_working_copy_and_marks_it_dirty()
    {
        var page = new ClientSettingsViewModel(_context);

        page.MinimizeInactive = true;
        page.MinimizeDelayMs = 750;
        page.AlwaysMaximize = true;
        page.RestorePositions = true;

        var c = _session.Profile.Clients;
        Assert.True(_session.IsDirty);
        Assert.True(c.MinimizeInactive);
        Assert.Equal(750, c.MinimizeDelayMs);
        Assert.True(c.AlwaysMaximize);
        Assert.True(c.RestorePositions);
    }

    [Fact]
    public void The_minimize_delay_is_only_editable_while_minimizing_is_on()
    {
        var page = new ClientSettingsViewModel(_context);
        page.MinimizeInactive = false;
        Assert.False(page.CanSetMinimizeDelay);

        var raised = new List<string?>();
        page.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        page.MinimizeInactive = true;

        Assert.True(page.CanSetMinimizeDelay);
        Assert.Contains(nameof(ClientSettingsViewModel.CanSetMinimizeDelay), raised);
    }

    [Fact]
    public async Task Replacing_the_working_copy_refreshes_the_clients_page()
    {
        var other = new Profile();
        other.Clients.MinimizeInactive = true;
        other.Clients.MinimizeDelayMs = 2500;
        _store.SaveProfile("Pvp", other);
        var page = new ClientSettingsViewModel(_context);

        await _session.OpenProfileAsync("Pvp");

        Assert.True(page.MinimizeInactive);
        Assert.Equal(2500, page.MinimizeDelayMs);
        Assert.True(page.CanSetMinimizeDelay);
    }

    // ## Layout buttons (the window's top bar)

    private ShellViewModel Shell() => new(_context);

    [Fact]
    public void Layout_buttons_are_off_while_the_engine_isnt_running()
    {
        _engine.QueryChanged = true;
        var shell = Shell();

        foreach (var layout in new[] { shell.ThumbnailLayout, shell.ClientLayout })
        {
            Assert.False(layout.CanUse);
            Assert.False(layout.SaveCommand.CanExecute(null));
            Assert.False(layout.RevertCommand.CanExecute(null));
        }
        Assert.Empty(_engine.LayoutRequests);
    }

    [Fact]
    public void Layout_buttons_are_off_until_the_engine_says_the_layout_moved()
    {
        var layout = Shell().ThumbnailLayout;

        _engine.Connect("Mining");
        Assert.Contains((LayoutTarget.Thumbnails, LayoutOperation.Query), _engine.LayoutRequests);
        Assert.False(layout.Changed);
        Assert.False(layout.CanUse);
        Assert.False(layout.SaveCommand.CanExecute(null));

        _engine.QueryChanged = true;
        _engine.RaiseLayoutChanged(LayoutTarget.Thumbnails);
        Assert.True(layout.CanUse);
        Assert.True(layout.SaveCommand.CanExecute(null));
        Assert.True(layout.RevertCommand.CanExecute(null));
    }

    [Fact]
    public void Each_layout_asks_again_only_for_its_own_layout_changes()
    {
        _engine.Connect("Mining");
        var shell = Shell();
        _engine.LayoutRequests.Clear();

        _engine.QueryChanged = true;
        _engine.RaiseLayoutChanged(LayoutTarget.Clients);

        Assert.Equal([(LayoutTarget.Clients, LayoutOperation.Query)], _engine.LayoutRequests);
        Assert.True(shell.ClientLayout.CanUse);
        Assert.False(shell.ThumbnailLayout.CanUse);
    }

    [Fact]
    public async Task The_timer_asks_again_while_the_engine_runs()
    {
        var shell = Shell();
        await shell.PollLayoutsAsync();
        Assert.Empty(_engine.LayoutRequests);

        _engine.Connect("Mining");
        _engine.LayoutRequests.Clear();
        // A client window moved by hand raises no event
        _engine.QueryChanged = true;
        await shell.PollLayoutsAsync();

        Assert.Equal(
            [(LayoutTarget.Thumbnails, LayoutOperation.Query), (LayoutTarget.Clients, LayoutOperation.Query)],
            _engine.LayoutRequests);
        Assert.True(shell.ThumbnailLayout.CanUse);
        Assert.True(shell.ClientLayout.CanUse);
    }

    [Fact]
    public void A_query_the_engine_fails_leaves_the_buttons_off()
    {
        _engine.Connect("Mining");
        var layout = Shell().ClientLayout;

        _engine.QueryChanged = true;
        _engine.LayoutError = "The engine can't read the window positions.";
        _engine.RaiseLayoutChanged(LayoutTarget.Clients);

        Assert.False(layout.CanUse);
        Assert.Null(layout.Error);
    }

    [Fact]
    public void Layout_buttons_follow_the_engine_to_another_profile()
    {
        _engine.QueryChanged = true;
        var layout = Shell().ClientLayout;

        // The window opens the engine's profile, so the buttons work on it
        _engine.Connect("Pvp");

        Assert.Equal("Pvp", _session.ProfileName);
        Assert.True(layout.CanUse);
    }

    [Fact]
    public void Layout_buttons_ask_again_when_the_engine_loads_another_profile()
    {
        _engine.Connect("Mining");
        var layout = Shell().ThumbnailLayout;
        _engine.LayoutRequests.Clear();

        _engine.QueryChanged = true;
        _engine.Connect("Pvp");

        Assert.Contains((LayoutTarget.Thumbnails, LayoutOperation.Query), _engine.LayoutRequests);
        Assert.True(layout.CanUse);
    }

    [Fact]
    public void Layout_buttons_are_off_when_the_engine_uses_another_profile()
    {
        // Normally the window follows the engine; a session made on another profile is the defensive case
        _engine.QueryChanged = true;
        _engine.Connect("Pvp");
        var session = new EditingSession(_store, _engine, new Prompts(), "Mining");
        var context = new PageContext(session, _engine, new Prompts(), _store, new AppOptions(_root, null), _ => { });
        var layout = new ShellViewModel(context).ClientLayout;

        Assert.True(layout.Changed);
        Assert.False(layout.CanUse);
        Assert.False(layout.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void Layout_buttons_follow_the_engine_and_the_edited_profile()
    {
        _engine.QueryChanged = true;
        var layout = Shell().ThumbnailLayout;
        var raised = new List<string?>();
        layout.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        _engine.Connect("Mining");
        Assert.True(layout.CanUse);
        Assert.True(layout.SaveCommand.CanExecute(null));
        Assert.True(layout.RevertCommand.CanExecute(null));
        Assert.Contains(nameof(LayoutButtonsViewModel.CanUse), raised);

        _session.Load("Pvp");
        Assert.False(layout.CanUse);
        Assert.False(layout.SaveCommand.CanExecute(null));

        _engine.Connect("Pvp");
        Assert.True(layout.CanUse);

        _engine.Disconnect();
        Assert.False(layout.Changed);
        Assert.False(layout.CanUse);
        Assert.False(layout.RevertCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_buttons_send_their_own_layout_request_and_then_ask_again()
    {
        _engine.QueryChanged = true;
        _engine.Connect("Mining");
        var shell = Shell();
        _engine.LayoutRequests.Clear();

        await shell.ThumbnailLayout.SaveCommand.ExecuteAsync(null);
        await shell.ThumbnailLayout.RevertCommand.ExecuteAsync(null);
        await shell.ClientLayout.SaveCommand.ExecuteAsync(null);
        await shell.ClientLayout.RevertCommand.ExecuteAsync(null);

        Assert.Equal(
            [
                (LayoutTarget.Thumbnails, LayoutOperation.Save),
                (LayoutTarget.Thumbnails, LayoutOperation.Query),
                (LayoutTarget.Thumbnails, LayoutOperation.Revert),
                (LayoutTarget.Thumbnails, LayoutOperation.Query),
                (LayoutTarget.Clients, LayoutOperation.Save),
                (LayoutTarget.Clients, LayoutOperation.Query),
                (LayoutTarget.Clients, LayoutOperation.Revert),
                (LayoutTarget.Clients, LayoutOperation.Query),
            ],
            _engine.LayoutRequests);
        Assert.Null(shell.ThumbnailLayout.Error);
        Assert.Null(shell.ClientLayout.Error);
    }

    [Fact]
    public async Task After_save_the_buttons_go_off_when_the_engine_says_nothing_moved()
    {
        _engine.QueryChanged = true;
        _engine.Connect("Mining");
        var layout = Shell().ClientLayout;
        Assert.True(layout.CanUse);

        _engine.SavedOnSave = true;
        await layout.SaveCommand.ExecuteAsync(null);

        Assert.Equal((LayoutTarget.Clients, LayoutOperation.Query), _engine.LayoutRequests[^1]);
        Assert.False(layout.CanUse);
    }

    [Fact]
    public async Task The_engines_error_message_is_shown_and_cleared_by_the_next_try()
    {
        _engine.QueryChanged = true;
        _engine.Connect("Mining");
        var layout = Shell().ThumbnailLayout;

        _engine.LayoutError = "The engine can't read the window positions.";
        await layout.SaveCommand.ExecuteAsync(null);
        Assert.Equal("The engine can't read the window positions.", layout.Error);

        _engine.LayoutError = null;
        await layout.SaveCommand.ExecuteAsync(null);
        Assert.Null(layout.Error);
    }

    // ## Fakes

    private sealed class Engine : ObservableObject, IEngineConnection
    {
        private bool _isConnected;
        private string? _currentProfile;

        public bool IsConnected { get => _isConnected; private set => SetProperty(ref _isConnected, value); }
        public string EngineVersion => IsConnected ? "1.0" : "";
        public string? CurrentProfile { get => _currentProfile; private set => SetProperty(ref _currentProfile, value); }
        public IReadOnlyList<string> Profiles => [];
        public IReadOnlyList<string> OnlineCharacters => [];
        public bool Suspended => false;
        public bool PreviewsPaused => false;
        public string StatusText => "";

        public List<(LayoutTarget, LayoutOperation)> LayoutRequests { get; } = [];
        public string? LayoutError { get; set; }

        /// <summary>What a query answers: the layout moved.</summary>
        public bool QueryChanged { get; set; }

        /// <summary>A save leaves nothing moved, so later queries answer false.</summary>
        public bool SavedOnSave { get; set; }

        public event EventHandler<string?>? SettingsChanged { add { } remove { } }
        public event EventHandler<LayoutTarget>? LayoutChanged;
        public event EventHandler? Exiting { add { } remove { } }

        public void Connect(string profile)
        {
            CurrentProfile = profile;
            IsConnected = true;
        }

        public void Disconnect()
        {
            IsConnected = false;
            CurrentProfile = null;
        }

        public Task RefreshAsync() => Task.CompletedTask;
        public Task<string?> SwitchProfileAsync(string profile, bool restoreClients = true) => Task.FromResult<string?>(null);
        public Task<string?> ReloadAsync() => Task.FromResult<string?>(null);

        public Task<LayoutResult> LayoutAsync(LayoutTarget target, LayoutOperation operation)
        {
            LayoutRequests.Add((target, operation));
            if (operation == LayoutOperation.Save && SavedOnSave && LayoutError is null)
                QueryChanged = false;
            var changed = operation == LayoutOperation.Query && LayoutError is null && QueryChanged;
            return Task.FromResult(new LayoutResult(LayoutError, changed));
        }

        public void RaiseLayoutChanged(LayoutTarget target) => LayoutChanged?.Invoke(this, target);

        public Task<RecordResult> RecordHotkeyAsync(TimeSpan timeout, PixelRect? stopArea = null) => Task.FromResult(new RecordResult(null, null));
        public Task CancelRecordAsync() => Task.CompletedTask;
        public Task<string?> RunActionAsync(BindingAction action) => Task.FromResult<string?>(null);
    }

    private sealed class Prompts : IPromptService
    {
        public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message) => Task.FromResult(UnsavedChangesChoice.DontSave);
        public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel") => Task.FromResult(true);
        public Task ShowMessageAsync(string title, string message, bool error = false) => Task.CompletedTask;
        public Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null) =>
            Task.FromResult<string?>(null);
    }
}
