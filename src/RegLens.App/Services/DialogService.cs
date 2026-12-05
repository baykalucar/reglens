using System.Windows;
using RegLens.App.Views;

namespace RegLens.App.Services;

public interface IDialogService
{
    void ShowError(string message, string? title = null);
    void ShowInfo(string message, string? title = null);
    bool Confirm(string message, string title, bool warning = false);
    string? Prompt(string title, string label, string initialText);
}

/// <summary>Native message boxes and small modal dialogs owned by the active window.</summary>
public sealed class DialogService : IDialogService
{
    private static Window? Owner => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public void ShowError(string message, string? title = null) =>
        Show(message, title ?? "RegLens", MessageBoxButton.OK, MessageBoxImage.Error);

    public void ShowInfo(string message, string? title = null) =>
        Show(message, title ?? "RegLens", MessageBoxButton.OK, MessageBoxImage.Information);

    public bool Confirm(string message, string title, bool warning = false) =>
        Show(message, title, MessageBoxButton.YesNo, warning ? MessageBoxImage.Warning : MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public string? Prompt(string title, string label, string initialText)
    {
        var dialog = new InputDialog(title, label, initialText) { Owner = Owner };
        return dialog.ShowDialog() == true ? dialog.Text : null;
    }

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult = MessageBoxResult.OK)
    {
        var owner = Owner;
        return owner is null
            ? MessageBox.Show(message, title, buttons, image, defaultResult)
            : MessageBox.Show(owner, message, title, buttons, image, defaultResult);
    }
}
