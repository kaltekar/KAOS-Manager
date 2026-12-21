using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using Kaos.Core.Settings;
using Kaos.Settings.Editing;
using Kaos.Settings.Services;
using Kaos.Settings.Shell;

namespace Kaos.Settings.Pages;

/// <summary>
/// Base for page view models. Page view models read from and write to the session's working copies
/// (<see cref="Profile"/>, <see cref="App"/>) directly and keep no settings of their own, so rebuilding
/// them never loses a change. See README.md.
/// </summary>
public abstract class PageViewModelBase : ObservableObject
{
    protected PageViewModelBase(PageContext context)
    {
        Context = context;
        Session.WorkingCopyReplaced += (_, e) => OnWorkingCopyReplaced(e);
    }

    public PageContext Context { get; }

    public EditingSession Session => Context.Session;

    /// <summary>The engine connection; pages bind to it for IsConnected, OnlineCharacters and so on.</summary>
    public IEngineConnection Engine => Context.Engine;

    public IPromptService Prompts => Context.Prompts;

    /// <summary>The working copy of the edited profile. Read it each time: it's a new object after a reload.</summary>
    protected Profile Profile => Session.Profile;

    /// <summary>The working copy of app.json. Read it each time: it's a new object after a reload.</summary>
    protected AppSettings App => Session.App;

    /// <summary>
    /// The working copy was replaced (another profile opened, discarded, the engine saved a layout). The
    /// default raises PropertyChanged for every property, which is enough for pages whose properties read
    /// straight from the model; pages with collections override it to rebuild them.
    /// </summary>
    protected virtual void OnWorkingCopyReplaced(WorkingCopyReplacedEventArgs e) => OnPropertyChanged(string.Empty);

    /// <summary>
    /// Called each time the page is shown, so it can pick up changes other pages made (a group renamed on
    /// the Groups page, shown on the Characters page). Nothing by default.
    /// </summary>
    public virtual void OnNavigatedTo() { }

    /// <summary>
    /// Writes a value into the working copy when it differs, then raises PropertyChanged and marks the
    /// session changed. For a property that reads straight from the model:
    /// <code>
    /// public int Opacity
    /// {
    ///     get => Profile.Thumbnails.Opacity;
    ///     set => SetModel(Profile.Thumbnails.Opacity, value, v => Profile.Thumbnails.Opacity = v);
    /// }
    /// </code>
    /// </summary>
    protected bool SetModel<T>(T current, T value, Action<T> apply, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(current, value))
            return false;
        apply(value);
        OnPropertyChanged(propertyName);
        Session.MarkChanged();
        return true;
    }

    /// <summary>Marks the session changed after an edit made without <see cref="SetModel"/> (adding to a list, say).</summary>
    protected void MarkChanged() => Session.MarkChanged();
}
