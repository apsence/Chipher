using System.Windows;
using System.Windows.Input;

namespace Chipher.Views;

public partial class Input : Window
{
    /// <summary>Значение, введённое пользователем. Доступно после DialogResult = true.</summary>
    public string InputText => InputBox.Text;
    
    public string ConfirmText { get; }

    public Input(string title, string confirmText = "ОК")
    {
        InitializeComponent();
        Title = title;
        ConfirmText = confirmText;
        DataContext = this;

        Loaded += (_, _) => { InputBox.Focus(); InputBox.SelectAll(); };
    }

    public void SetInitialText(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
            InputBox.Text = text;
    }
    
    private void Header_DragMove(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(InputBox.Text))
            return;

        DialogResult = true;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
        => DialogResult = false;
}
