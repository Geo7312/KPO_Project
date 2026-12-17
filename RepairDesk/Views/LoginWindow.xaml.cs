using System.Windows;
using RepairDesk.Domain;
using RepairDesk.Services;

namespace RepairDesk.Views;

public partial class LoginWindow : Window
{
    private readonly StaffService _staff = new();
    private readonly bool _first;
    public Employee? Employee { get; private set; }

    public LoginWindow()
    {
        InitializeComponent();
        _first = !_staff.HasAccounts();
        InitialFields.Visibility = _first ? Visibility.Visible : Visibility.Collapsed;
        Heading.Text = _first ? "Первый запуск" : "Вход сотрудника";
        Submit.Content = _first ? "Создать администратора" : "Войти";
    }

    private void Submit_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Employee = _first ? _staff.Bootstrap(Login.Text, EmployeeName.Text, Password.Password) : _staff.SignIn(Login.Text, Password.Password);
            DialogResult = true;
        }
        catch (Exception error) { Error.Text = error.Message; }
    }
}
