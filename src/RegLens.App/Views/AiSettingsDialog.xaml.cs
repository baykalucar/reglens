using System.Windows;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class AiSettingsDialog : Window
{
    private readonly AiSettingsViewModel _model;

    public AiSettingsDialog(AiSettingsViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        Loaded += (_, _) => EnabledBox.Focus();
    }

    // PasswordBox does not support binding by design; the key is handed to the view model directly.
    private void OnPasswordChanged(object sender, RoutedEventArgs e) => _model.NewKey = KeyBox.Password;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_model.Save())
        {
            KeyBox.Clear();
            DialogResult = true;
        }
    }
}
