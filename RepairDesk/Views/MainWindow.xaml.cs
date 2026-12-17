using System.Windows;
using System.Windows.Controls;
using System.Linq;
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
            AssignmentControls.Visibility = Visibility.Collapsed;
        }
    }

    private void AddEmployee_Click(object sender, RoutedEventArgs e)
    {
        ((MainViewModel)DataContext).AddEmployee(EmployeePassword.Password);
        EmployeePassword.Clear();
    }

    private void ClearOrderSelections_Click(object sender, RoutedEventArgs e)
    {
        var panel = (StackPanel)((FrameworkElement)sender).Parent;
        foreach (var selection in panel.Children.OfType<ComboBox>()) selection.SelectedIndex = -1;
    }
}
