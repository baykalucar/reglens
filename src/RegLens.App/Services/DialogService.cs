using System.Windows;
using RegLens.App.Infrastructure;
using RegLens.App.ViewModels;
using RegLens.App.Views;

namespace RegLens.App.Services;

public interface IDialogService
{
    void ShowError(string message, string? title = null);
    void ShowInfo(string message, string? title = null);
    bool Confirm(string message, string title, bool warning = false);
    string? Prompt(string title, string label, string initialText);

    /// <summary>Shows the value editor. Returns true when the user accepted valid data.</summary>
    bool EditValue(EditValueViewModel editor);

    /// <summary>Shows the change preview. Returns true only on explicit approval.</summary>
    bool ApproveChange(ChangePreviewViewModel preview);

    void ShowChangeHistory(ChangeHistoryViewModel history);

    void ShowOrganizeFavorites(OrganizeFavoritesViewModel favorites);

    /// <summary>Confirmation with an optional acknowledgement check box that must be ticked before OK is enabled.</summary>
    bool ConfirmWithAcknowledgement(string title, string message, string? acknowledgement, string okText);

    /// <summary>Shows the research dialog modally. Nothing is sent unless the user chooses Send in it.</summary>
    void ShowResearch(ResearchViewModel research);

    /// <summary>Shows the AI provider settings. Returns true when they were saved.</summary>
    bool EditAiSettings(AiSettingsViewModel settings);

    /// <summary>Shows the Settings window. Returns true when settings were saved.</summary>
    bool EditSettings(SettingsViewModel settings);

    string? PickFolder(string title);

    string? OpenFile(string title, string filter);

    string? SaveFile(string title, string filter, string fileName);

    /// <summary>Shows a modeless window owned by the main window.</summary>
    void ShowWindow(Window window);

    /// <summary>Shows a single modeless tool window, creating it on first use.</summary>
    void ShowToolWindow<TWindow>(Func<TWindow> create) where TWindow : Window;
}

/// <summary>Native message boxes and small modal dialogs owned by the active window.</summary>
public sealed class DialogService(ThemeManager theme) : IDialogService
{
    private T Prepare<T>(T window, Window? owner) where T : Window
    {
        window.Owner = owner;
        // WindowStartupLocation is not a dependency property, so it cannot be set by the DialogWindow style.
        window.WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        theme.Attach(window);
        return window;
    }

    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public void ShowError(string message, string? title = null) =>
        Show(message, title ?? "RegLens", MessageBoxButton.OK, MessageBoxImage.Error);

    public void ShowInfo(string message, string? title = null) =>
        Show(message, title ?? "RegLens", MessageBoxButton.OK, MessageBoxImage.Information);

    public bool Confirm(string message, string title, bool warning = false) =>
        Show(message, title, MessageBoxButton.YesNo, warning ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public string? Prompt(string title, string label, string initialText)
    {
        var dialog = Prepare(new InputDialog(title, label, initialText), Owner);
        return dialog.ShowDialog() == true ? dialog.Text : null;
    }

    public void ShowOrganizeFavorites(OrganizeFavoritesViewModel favorites) =>
        Prepare(new OrganizeFavoritesDialog(favorites), Owner).ShowDialog();

    public bool EditValue(EditValueViewModel editor) => Prepare(new EditValueDialog(editor), Owner).ShowDialog() == true;

    public bool ApproveChange(ChangePreviewViewModel preview) => Prepare(new ChangePreviewDialog(preview), Owner).ShowDialog() == true;

    public void ShowChangeHistory(ChangeHistoryViewModel history)
    {
        var existing = Application.Current?.Windows.OfType<ChangeHistoryWindow>().FirstOrDefault();
        if (existing is not null)
        {
            history.Refresh();
            existing.Activate();
            return;
        }
        Prepare(new ChangeHistoryWindow(history), Application.Current?.MainWindow).Show();
    }

    public bool ConfirmWithAcknowledgement(string title, string message, string? acknowledgement, string okText) =>
        Prepare(new ConfirmDialog(title, message, acknowledgement, okText), Owner).ShowDialog() == true;

    public void ShowResearch(ResearchViewModel research) => Prepare(new ResearchDialog(research), Owner).ShowDialog();

    public bool EditAiSettings(AiSettingsViewModel settings) => Prepare(new AiSettingsDialog(settings), Owner).ShowDialog() == true;

    public bool EditSettings(SettingsViewModel settings) => Prepare(new SettingsDialog(settings), Owner).ShowDialog() == true;

    public string? PickFolder(string title)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title };
        return (Owner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true ? dialog.FolderName : null;
    }

    public string? OpenFile(string title, string filter)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return (Owner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true ? dialog.FileName : null;
    }

    public string? SaveFile(string title, string filter, string fileName)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = title, Filter = filter, FileName = fileName, OverwritePrompt = true, AddExtension = true };
        return (Owner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true ? dialog.FileName : null;
    }

    public void ShowWindow(Window window) => Prepare(window, Application.Current?.MainWindow).Show();

    public void ShowToolWindow<TWindow>(Func<TWindow> create) where TWindow : Window
    {
        var existing = Application.Current?.Windows.OfType<TWindow>().FirstOrDefault();
        if (existing is not null)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var window = Prepare(create(), Application.Current?.MainWindow);
        window.Show();
    }

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult = MessageBoxResult.OK)
    {
        var owner = Owner;
        return owner is null
            ? MessageBox.Show(message, title, buttons, image, defaultResult)
            : MessageBox.Show(owner, message, title, buttons, image, defaultResult);
    }
}
