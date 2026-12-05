using System.Windows;

namespace RegLens.App.Views;

public partial class InputDialog : Window
{
    public InputDialog(string title, string label, string initialText)
    {
        InitializeComponent();
        Title = title;
        Prompt.Content = label;
        Input.Text = initialText;
        Input.SelectAll();
        System.Windows.Automation.AutomationProperties.SetName(Input, label.Replace("_", string.Empty, StringComparison.Ordinal));
    }

    public string Text => Input.Text;

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
