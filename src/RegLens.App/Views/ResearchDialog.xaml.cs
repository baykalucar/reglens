using System.ComponentModel;
using System.Windows;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class ResearchDialog : Window
{
    private readonly ResearchViewModel _model;

    public ResearchDialog(ResearchViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        Loaded += (_, _) => (SendButton.IsEnabled ? SendButton : CloseButton).Focus();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        // Closing while a request runs cancels it; the answer is then discarded.
        if (_model.IsRunning && _model.CancelCommand.CanExecute(null)) _model.CancelCommand.Execute(null);
        base.OnClosing(e);
    }
}
