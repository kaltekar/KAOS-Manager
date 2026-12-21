using Kaos.Core.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Services;

namespace Kaos.Settings.Shell;

/// <summary>
/// Everything a page needs, handed to its constructor.
/// </summary>
/// <param name="Session">The working copies of the edited profile and app.json, saving and dirty tracking.</param>
/// <param name="Engine">The engine connection: state, events and requests.</param>
/// <param name="Prompts">Dialogs (confirm, ask for a name, show a message).</param>
/// <param name="Store">The settings files, for operations on whole profiles (create, rename, delete).</param>
/// <param name="Options">The command line (settings folder, test instance).</param>
/// <param name="Navigate">Shows another page by its key: "profiles", "characters", "groups", "thumbnails", "app", "about".</param>
public sealed record PageContext(
    EditingSession Session,
    IEngineConnection Engine,
    IPromptService Prompts,
    SettingsStore Store,
    AppOptions Options,
    Action<string> Navigate);
