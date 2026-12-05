using System.Windows;
using System.Windows.Input;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class ChangeHistoryWindow : Window
{
    public ChangeHistoryWindow(ChangeHistoryViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ChangeHistoryViewModel vm && vm.GoToCommand.CanExecute(null)) vm.GoToCommand.Execute(null);
    }
}
