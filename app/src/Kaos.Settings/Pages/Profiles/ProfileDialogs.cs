namespace Kaos.Settings.Pages.Profiles;

/// <summary>The dialogs the Profiles page opens; the page shows the real ones, tests answer in code.</summary>
public interface IProfileDialogs
{
    /// <summary>Asks for profile files to import, starting in <paramref name="initialFolder"/>. Null when cancelled.</summary>
    IReadOnlyList<string>? PickFilesToImport(string initialFolder);

    /// <summary>Asks where to export a profile, suggesting <paramref name="fileName"/>. Null when cancelled.</summary>
    string? PickExportFile(string fileName);

    /// <summary>Shows the import (the files' profiles to tick, then the results) as a modal dialog; returns when it's closed.</summary>
    void ShowImport(ImportViewModel import);
}
