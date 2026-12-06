using RegLens.App.Resources;
using System.Windows;
using System.Windows.Controls;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class EditValueDialog : Window
{
    private readonly EditValueViewModel _vm;

    public EditValueDialog(EditValueViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        if (vm.IsMultiline)
        {
            DataBox.AcceptsReturn = true;
            DataBox.TextWrapping = vm.IsBinary ? TextWrapping.Wrap : TextWrapping.NoWrap;
            DataBox.Height = 180;
            DataBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            DataBox.HorizontalScrollBarVisibility = vm.IsBinary ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            DataBox.VerticalContentAlignment = VerticalAlignment.Top;
        }
        if (vm.IsBinary) DataBox.FontFamily = (System.Windows.Media.FontFamily)FindResource("MonoFont");
        if (vm.IsReadOnly) CancelButton.Content = Strings.Close;

        Loaded += (_, _) =>
        {
            var target = vm.IsNameEditable ? NameBox : DataBox;
            target.Focus();
            target.SelectAll();
        };
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_vm.CanAccept) DialogResult = true;
    }
}
