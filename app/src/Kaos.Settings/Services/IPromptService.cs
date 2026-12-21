namespace Kaos.Settings.Services;

public enum UnsavedChangesChoice
{
    Save,
    DontSave,
    Cancel,
}

/// <summary>
/// Questions for the user. The app shows them as dialogs over the settings window; tests answer them in
/// code. Kept free of WPF types so view models that ask questions can be tested.
/// </summary>
public interface IPromptService
{
    /// <summary>Save, Don't save or Cancel, for unsaved changes. <paramref name="message"/> says what is about to happen.</summary>
    Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message);

    /// <summary>A yes-or-no question; true for the confirm button. <paramref name="confirmText"/> labels that button ("Delete", say).</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel");

    /// <summary>A message with an OK button.</summary>
    Task ShowMessageAsync(string title, string message, bool error = false);

    /// <summary>
    /// Asks for a line of text (a name, say). <paramref name="validate"/> returns why the text can't be
    /// used, or null; the OK button stays disabled while there's a problem. With <paramref name="suggestions"/>
    /// the text can also be picked from them. Null when cancelled.
    /// </summary>
    Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null);
}
