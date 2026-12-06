using RegLens.App.Resources;
using System.Windows;
using RegLens.App.ViewModels;

namespace RegLens.App.Views;

public partial class ChangePreviewDialog : Window
{
    private readonly ChangePreviewViewModel _vm;

    public ChangePreviewDialog(ChangePreviewViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        // Enter applies only low-impact changes; risky ones need a deliberate click after the acknowledgement.
        ApplyButton.IsDefault = vm.Preview.CanApply && !vm.RequiresAcknowledgement;
        CancelButton.IsDefault = !ApplyButton.IsDefault;
        if (!vm.Preview.CanApply) CancelButton.Content = Strings.Close;
        Loaded += (_, _) => (ApplyButton.IsDefault ? ApplyButton : CancelButton).Focus();
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        if (_vm.CanApply) DialogResult = true;
    }
}
