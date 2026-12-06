using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class UndescribedReportWindow : Window
{
    private readonly UndescribedReportViewModel _vm;

    public UndescribedReportWindow(UndescribedReportViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        Activated += (_, _) => vm.OnActivated();
        Closed += (_, _) => vm.Cancel();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void Open()
    {
        if (_vm.GoToCommand.CanExecute(null)) _vm.GoToCommand.Execute(null);
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(RowList, source) is ListViewItem) Open();
    }

    private void OnRowKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Open();
                e.Handled = true;
                break;
            case Key.Space when _vm.SelectedRow is { } row && Keyboard.FocusedElement is ListViewItem:
                row.IsChecked = !row.IsChecked;
                e.Handled = true;
                break;
        }
    }
}
