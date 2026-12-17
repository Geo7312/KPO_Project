using System.Windows;
using RepairDesk.ViewModels;
using RepairDesk.Domain;

namespace RepairDesk.Views;

public partial class MainWindow : Window
{
    public MainWindow(Employee? employee = null)
    {
        InitializeComponent();
        DataContext = new MainViewModel(employee);
        if (employee is null)
        {
            Title = "RepairDesk — прототип";
            ReleaseTabs.Visibility = Visibility.Collapsed;
            CustomersTab.Visibility = Visibility.Collapsed;
            StaffTab.Visibility = Visibility.Collapsed;
            RatesTab.Visibility = Visibility.Collapsed;
            CompanyTab.Visibility = Visibility.Collapsed;
            AssignmentControls.Visibility = Visibility.Collapsed;
        }
    }

    private void AddEmployee_Click(object sender, RoutedEventArgs e)
    {
        ((MainViewModel)DataContext).AddEmployee(EmployeePassword.Password);
        EmployeePassword.Clear();
    }

    private void OpenDocuments_Click(object sender, RoutedEventArgs e) => ((MainViewModel)DataContext).OpenDocuments(this);
}
