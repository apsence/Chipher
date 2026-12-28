using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Chipher.Views;

public partial class Alert : Window
{
    public string ConfirmText { get; }

    public Alert(string title, string message, string confirmText = "ОК")
    {
        InitializeComponent();
        Title = title;
        ConfirmText = confirmText;
        MessageTextBlock.Text = message;
        DataContext = this;
    }

    public Alert(string title, Action<TextBlock> buildMessage, string confirmText = "ОК")
    {
        InitializeComponent();
        Title = title;
        ConfirmText = confirmText;
        buildMessage(MessageTextBlock);
        DataContext = this;
    }

    private void Header_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;
    private void CloseButton_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
