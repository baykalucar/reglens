using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class RegFileWindow : Window
{
    private readonly RegFileViewModel _vm;

    public RegFileWindow(RegFileViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(RowList, source) is ListViewItem
            && _vm.GoToCommand.CanExecute(null))
        {
            _vm.GoToCommand.Execute(null);
        }
    }
}
