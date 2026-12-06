using System.Windows;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class SettingsDialog : Window
{
    private readonly SettingsViewModel _model;

    public SettingsDialog(SettingsViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_model.Save()) DialogResult = true;
    }
}
