using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class FindWindow : Window
{
    private readonly FindViewModel _vm;

    public FindWindow(FindViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        Activated += (_, _) => vm.OnActivated();
        Closed += (_, _) => vm.Cancel();
        InputBindings.Add(new KeyBinding(new Infrastructure.RelayCommand(Close), Key.Escape, ModifierKeys.None));
    }

    private void Open()
    {
        if (_vm.GoToCommand.CanExecute(null)) _vm.GoToCommand.Execute(null);
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(ResultList, source) is ListViewItem) Open();
    }

    private void OnResultKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Open();
        e.Handled = true;
    }
}
