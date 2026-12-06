using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class OrganizeFavoritesDialog : Window
{
    private readonly OrganizeFavoritesViewModel _vm;

    public OrganizeFavoritesDialog(OrganizeFavoritesViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        vm.CloseRequested += (_, _) => Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(FavoriteList, source) is ListViewItem)
            Execute(_vm.OpenCommand);
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        var command = e.Key switch
        {
            Key.Enter => _vm.OpenCommand,
            Key.F2 => _vm.RenameCommand,
            Key.Delete => _vm.DeleteCommand,
            _ => null,
        };
        if (command is null) return;
        Execute(command);
        e.Handled = true;
    }

    private static void Execute(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }
}
