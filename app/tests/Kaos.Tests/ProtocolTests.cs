using Kaos.Core.Hotkeys;
using Kaos.Core.Protocol;
using Kaos.Core.Settings;

namespace Kaos.Tests;

public class ProtocolTests
{
    public static TheoryData<PipeMessage> Messages() =>
    [
        new HelloRequest { Id = 1, Client = "streamdeck" },
        new GetStateRequest { Id = 2 },
        new SubscribeRequest { Id = 3 },
        new SwitchProfileRequest { Id = 4, Profile = "Min - Mining 5" },
        new SwitchProfileRequest { Id = 4, Profile = "Mining 5", RestoreClients = false },
        new ReloadRequest { Id = 5 },
        new LayoutRequest { Id = 6, Target = LayoutTarget.Clients, Operation = LayoutOperation.Revert },
        new RecordHotkeyRequest { Id = 7, TimeoutMs = 3000 },
        new RecordHotkeyRequest { Id = 8, StopArea = new PixelRect(100, 200, 104, 32) },
        new CancelRecordRequest { Id = 8 },
        new RunActionRequest { Id = 9, Action = new CycleGroupAction { Group = "Miners", Direction = CycleDirection.Back } },
        new OpenSettingsRequest { Id = 10 },
        new QuitRequest { Id = 11 },
        new QuitRequest { Id = 11, CloseSettings = true },
        new SetProfileIconRequest { Id = 12, Profile = "Min - Mining 5", Icon = new ProfileIcon { Kind = ProfileIconKind.Symbol, Symbol = "pick", Color = "amber" } },
        new SetProfileIconRequest { Id = 13, Profile = "Min - Mining 5" },
        new HelloResponse { Id = 1, AppVersion = "2.0.0" },
        new OkResponse { Id = 4 },
        new ErrorResponse { Id = 4, Message = "No such profile" },
        new StateResponse { Id = 2, State = new EngineState { Profile = "Default", Profiles = ["Default", "Mining 5"], OnlineCharacters = ["Alt One"], Suspended = true } },
        new StateResponse { Id = 2, State = new EngineState { Profile = "PVP", ProfileIcons = { ["PVP"] = new ProfileIcon { Kind = ProfileIconKind.Portrait, Character = "Alt One" } } } },
        new LayoutResponse { Id = 6, Changed = true },
        new RecordedResponse { Id = 7, Hotkey = Hotkey.Parse("Ctrl + XButton1") },
        new RecordedResponse { Id = 7 },
        new ProfileChangedEvent { Profile = "Mining 5" },
        new CharacterOnlineEvent { Character = "Alt One" },
        new CharacterOfflineEvent { Character = "Alt One" },
        new LayoutChangedEvent { Target = LayoutTarget.Thumbnails },
        new SuspendedChangedEvent { Suspended = true },
        new SettingsChangedEvent { Profile = "Mining 5" },
        new SettingsChangedEvent(),
        new ExitingEvent(),
    ];

    [Theory]
    [MemberData(nameof(Messages))]
    public void EveryMessageRoundTripsOnOneLine(PipeMessage message)
    {
        var line = PipeProtocol.Encode(message);
        Assert.DoesNotContain('\n', line);
        var back = PipeProtocol.Decode(line);
        Assert.IsType(message.GetType(), back);
        Assert.Equal(line, PipeProtocol.Encode(back));
    }

    [Fact]
    public void LinesAreReadableJson()
    {
        Assert.Equal("{\"type\":\"switchProfile\",\"profile\":\"Mining 5\",\"id\":4}",
            PipeProtocol.Encode(new SwitchProfileRequest { Id = 4, Profile = "Mining 5" }));
        Assert.Equal("{\"type\":\"runAction\",\"action\":{\"type\":\"toggleSuspend\"},\"id\":1}",
            PipeProtocol.Encode(new RunActionRequest { Id = 1, Action = new ToggleSuspendAction() }));
    }

    [Fact]
    public void The_plugins_icon_request_reads_as_sent()
    {
        // As the Stream Deck plugin writes it
        var msg = PipeProtocol.Decode("{\"type\":\"setProfileIcon\",\"profile\":\"PVP\",\"icon\":{\"kind\":\"initials\",\"initials\":\"PVP\",\"color\":\"red\"},\"id\":3}");
        var icon = Assert.IsType<SetProfileIconRequest>(msg).Icon!;
        Assert.Equal(ProfileIconKind.Initials, icon.Kind);
        Assert.Equal("PVP", icon.Initials);
        Assert.Equal("red", icon.Color);
        Assert.Null(Assert.IsType<SetProfileIconRequest>(PipeProtocol.Decode("{\"type\":\"setProfileIcon\",\"profile\":\"PVP\",\"id\":4}")).Icon);
    }

    [Fact]
    public void HandWrittenRequestsAreAccepted()
    {
        // What a Stream Deck plugin written in TypeScript would send: any property order, extra fields ignored
        var msg = PipeProtocol.Decode("{\"id\":7,\"profile\":\"Group B\",\"type\":\"switchProfile\",\"sentAt\":123}");
        Assert.Equal("Group B", Assert.IsType<SwitchProfileRequest>(msg).Profile);
        Assert.Equal(7, msg.Id);
    }

    [Fact]
    public void Switch_profile_restores_clients_unless_told_not_to()
    {
        // Older clients don't send it: restore, as before
        var old = Assert.IsType<SwitchProfileRequest>(PipeProtocol.Decode("{\"type\":\"switchProfile\",\"profile\":\"Mining 5\",\"id\":3}"));
        Assert.Null(old.RestoreClients);
        Assert.Equal("{\"type\":\"switchProfile\",\"profile\":\"Mining 5\",\"restoreClients\":false,\"id\":4}",
            PipeProtocol.Encode(new SwitchProfileRequest { Id = 4, Profile = "Mining 5", RestoreClients = false }));
        var keep = Assert.IsType<SwitchProfileRequest>(PipeProtocol.Decode("{\"type\":\"switchProfile\",\"profile\":\"Mining 5\",\"restoreClients\":false,\"id\":5}"));
        Assert.False(keep.RestoreClients);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"id\":1}")]
    [InlineData("{\"type\":\"selfDestruct\",\"id\":1}")]
    [InlineData("{\"type\":\"switchProfile\",\"id\":1}")]
    public void BadLinesAreRejected(string line) => Assert.Throws<FormatException>(() => PipeProtocol.Decode(line));

    [Fact]
    public void PipeNameIsPerUser() => Assert.StartsWith("KAOS-Manager-S-1-5-", PipeProtocol.PipeName);
}
