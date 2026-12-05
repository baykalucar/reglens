using System.Windows;
using System.Windows.Automation;

namespace RegLens.App.Views;

/// <summary>A confirmation that can require an explicit acknowledgement check box before the action is enabled.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string? acknowledgement, string okText)
    {
        InitializeComponent();
        Title = title;
        Message.Text = message;
        OkButton.Content = okText;
        if (acknowledgement is not null)
        {
            Acknowledge.Visibility = Visibility.Visible;
            AcknowledgeText.Text = acknowledgement;
            AutomationProperties.SetName(Acknowledge, acknowledgement);
            OkButton.IsEnabled = false;
            CancelButton.IsDefault = true;
        }
        else
        {
            OkButton.IsDefault = true;
        }
        Loaded += (_, _) => (OkButton.IsDefault ? OkButton : CancelButton).Focus();
    }

    private void OnAcknowledgeChanged(object sender, RoutedEventArgs e) => OkButton.IsEnabled = Acknowledge.IsChecked == true;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (OkButton.IsEnabled) DialogResult = true;
    }
}
