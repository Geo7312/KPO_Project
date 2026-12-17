using System.Windows;
using System.IO;
using RepairDesk.Data;
using RepairDesk.Views;

namespace RepairDesk;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var prototype = e.Args.Contains("--prototype");
        if (prototype)
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RepairDesk");
            Directory.CreateDirectory(folder);
            Environment.SetEnvironmentVariable("REPAIRDESK_DB_PATH", Path.Combine(folder, "prototype.db"));
        }
        try
        {
            using (var db = new RepairDbContext()) db.Initialize();
            if (prototype)
            {
                MainWindow = new MainWindow();
            }
            else
            {
                var login = new LoginWindow();
                if (login.ShowDialog() != true || login.Employee is null) { Shutdown(); return; }
                MainWindow = new MainWindow(login.Employee);
            }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show(error.Message, "RepairDesk");
            Shutdown(1);
        }
    }
}
