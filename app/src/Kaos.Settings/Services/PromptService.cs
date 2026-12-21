using System.Windows;

namespace Kaos.Settings.Services;

/// <summary>Asks the user with <see cref="PromptWindow"/> dialogs, over the main window.</summary>
public sealed class PromptService : IPromptService
{
    private static Window? Owner => Application.Current?.MainWindow;

    public Task<UnsavedChangesChoice> AskUnsavedChangesAsync(string message)
    {
        var window = PromptWindow.Create(Owner, "Unsaved changes", message);
        window.AddButton("Save", UnsavedChangesChoice.Save, isDefault: true);
        window.AddButton("Don't save", UnsavedChangesChoice.DontSave);
        window.AddButton("Cancel", UnsavedChangesChoice.Cancel, isCancel: true);
        window.ShowDialog();
        return Task.FromResult(window.Result as UnsavedChangesChoice? ?? UnsavedChangesChoice.Cancel);
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirmText = "OK", bool destructive = false, string cancelText = "Cancel")
    {
        var window = PromptWindow.Create(Owner, title, message);
        // A destructive action isn't the default, so Enter can't do it by accident
        window.AddButton(confirmText, true, isDefault: !destructive);
        window.AddButton(cancelText, false, isCancel: true);
        return Task.FromResult(window.ShowDialog() == true && window.Result is true);
    }

    public Task ShowMessageAsync(string title, string message, bool error = false)
    {
        var window = PromptWindow.Create(Owner, title, message);
        window.AddButton("OK", true, isDefault: true, isCancel: true);
        window.ShowDialog();
        return Task.CompletedTask;
    }

    public Task<string?> AskTextAsync(string title, string message, string initialText = "", Func<string, string?>? validate = null, string confirmText = "OK", IReadOnlyList<string>? suggestions = null)
    {
        var window = PromptWindow.Create(Owner, title, message);
        window.AddButton(confirmText, true, isDefault: true);
        window.AddButton("Cancel", false, isCancel: true);
        window.ShowInput(initialText, validate, suggestions);
        return Task.FromResult(window.ShowDialog() == true && window.Result is true ? window.InputText : null);
    }
}
