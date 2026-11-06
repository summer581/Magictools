using System.Windows;

namespace MagicTools.Views;

public partial class PromptWindow : Window
{
    public string Value1 => Box1.Text.Trim();
    public string Value2 => Box2.Text.Trim();

    public PromptWindow(string heading, string hint, string label1, string value1, string? label2 = null, string? value2 = null)
    {
        InitializeComponent();
        Heading.Text = heading;
        Hint.Text = hint;
        Label1.Text = label1;
        Box1.Text = value1;
        if (string.IsNullOrEmpty(label2))
        {
            Label2.Visibility = Visibility.Collapsed;
            Box2.Visibility = Visibility.Collapsed;
        }
        else
        {
            Label2.Text = label2;
            Box2.Text = value2 ?? "";
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
