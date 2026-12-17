using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using RepairDesk.Data;
using RepairDesk.Domain;
using RepairDesk.Services;
using RepairDesk.ViewModels;
using RepairDesk.Views;

namespace RepairDesk.Tests;

[NonParallelizable]
[Apartment(ApartmentState.STA)]
public sealed class ReleaseAcceptanceTests
{
    private string _directory = null!;
    private string? _previousDatabase;
    private AccessService _access = null!;
    private OrderService _orders = null!;
    private CatalogService _catalog = null!;
    private InventoryService _inventory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Directory.CreateTempSubdirectory("repairdesk-acceptance-").FullName;
        _previousDatabase = Environment.GetEnvironmentVariable("REPAIRDESK_DB_PATH");
        Environment.SetEnvironmentVariable("REPAIRDESK_DB_PATH", Path.Combine(_directory, "test.db"));
        using var db = new RepairDbContext();
        db.Initialize();
        _access = new AccessService { CurrentRole = UserRole.Administrator };
        _orders = new OrderService(_access);
        _catalog = new CatalogService(_access);
        _inventory = new InventoryService(_access);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("REPAIRDESK_DB_PATH", _previousDatabase);
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    [Test]
    [Property("Jira", "KAN-4 KAN-5 KAN-6 KAN-7 KAN-22")]
    public void CustomerDevicesAndOrderSearch()
    {
        Assert.Throws<ArgumentException>(() => _catalog.SaveCustomer(null, "", ""));
        _catalog.SaveCustomer(null, "Клиент", "111");
        _catalog.SaveCustomer(null, "Другой", "222");
        var client = _catalog.Customers("клиент").Single();
        _catalog.SaveCustomer(client.Id, "Иванова Анна", "123");
        _catalog.SaveDevice(client.Id, null, "Ноутбук", "X", "ABC");
        var device = _catalog.Customers("123").Single().Devices.Single();
        _catalog.SaveDevice(client.Id, device.Id, "Ноутбук", "X2", "ABC");
        Assert.That(_catalog.Customers("222").Single().Devices, Is.Empty);
        Assert.Throws<ArgumentException>(() => _orders.Create("", "", "", "", "", ""));
        var first = _orders.Create("", "", "", "", "", "Нет изображения", "Блок питания", device.Id);
        var second = NewOrder();
        Assert.That(first.Number, Is.Not.EqualTo(second.Number));
        foreach (var query in new[] { first.Number, "иванова", "X2", "ABC" })
            Assert.That(_orders.GetOrders(query, OrderStatus.Accepted).Single().Id, Is.EqualTo(first.Id));
        var saved = _orders.GetOrders(first.Number).Single();
        Assert.That((saved.Accessories, saved.Problem), Is.EqualTo(("Блок питания", "Нет изображения")));
        Assert.That(_orders.GetOrders("нет совпадений"), Is.Empty);
    }

    [Test]
    [Property("Jira", "KAN-5 KAN-6")]
    public void ExistingDeviceFillsNewOrderAndUsesSavedRecord()
    {
        _catalog.SaveCustomer(null, "Анна", "123");
        var client = _catalog.Customers().Single();
        _catalog.SaveDevice(client.Id, null, "Ноутбук", "Model A", "SER-1");
        _catalog.SaveDevice(client.Id, null, "ПК", "Model B", "SER-2");
        _catalog.SaveRate(null, "Диагностика", 500);

        var view = new MainViewModel
        {
            ProblemInput = "Не запускается",
            AccessoriesInput = "Кабель",
        };
        view.RateForOrder = view.Rates.Single();
        view.ExistingDevice = view.DevicesForOrder.Single(x => x.SerialNumber == "SER-1");
        Assert.That((view.CustomerInput, view.PhoneInput, view.DeviceTypeInput, view.DeviceModelInput, view.SerialInput),
            Is.EqualTo(("Анна", "123", "Ноутбук", "Model A", "SER-1")));
        Assert.That(view.HasExistingDevice, Is.True);

        view.ExistingDevice = view.DevicesForOrder.Single(x => x.SerialNumber == "SER-2");
        Assert.That((view.DeviceTypeInput, view.DeviceModelInput, view.SerialInput), Is.EqualTo(("ПК", "Model B", "SER-2")));
        view.CreateOrderCommand.Execute(null);
        Assert.That(view.SelectedOrder?.DeviceId, Is.EqualTo(view.ExistingDevice!.Id));
        Assert.That(view.SelectedOrder?.Estimate, Is.EqualTo(500));

        view.ClearExistingDeviceCommand.Execute(null);
        Assert.That(view.HasExistingDevice, Is.False);
        Assert.That((view.CustomerInput, view.PhoneInput, view.DeviceTypeInput, view.DeviceModelInput, view.SerialInput),
            Is.EqualTo(("", "", "", "", "")));
        Assert.That((view.ProblemInput, view.AccessoriesInput, view.RateForOrder?.Name),
            Is.EqualTo(("Не запускается", "Кабель", "Диагностика")));
        Assert.That(_catalog.Customers().Single().Devices, Has.Count.EqualTo(2));
    }

    [Test]
    [Property("Jira", "KAN-8 KAN-9 KAN-10 KAN-12 KAN-18 KAN-23 KAN-24")]
    public void EstimateAndHistoryFollowOrderLifecycle()
    {
        var order = NewOrder();
        Assert.Throws<InvalidOperationException>(() => _orders.Issue(order.Id));
        Assert.Throws<InvalidOperationException>(() => _orders.Approve(order.Id));
        _orders.StartDiagnosis(order.Id);
        _orders.SaveDiagnosis(order.Id, "Неисправен SSD", "Заменить накопитель");
        _orders.ChangePlan(order.Id, "Диагностика", 400);
        _orders.ChangePlan(order.Id, "Замена", 800);
        Assert.That(Find(order.Id).Estimate, Is.EqualTo(1200));
        var item = _orders.GetPlan(order.Id).Single(x => x.Description == "Диагностика");
        _orders.ChangePlan(order.Id, "", 0, item.Id);
        _orders.Approve(order.Id);
        Assert.Throws<InvalidOperationException>(() => _orders.ChangePlan(order.Id, "После согласования", 50));
        Assert.Throws<InvalidOperationException>(() => _orders.SaveDiagnosis(order.Id, "Повтор", "Повтор"));
        _orders.SetReady(order.Id);
        _orders.Issue(order.Id);
        var saved = Find(order.Id);
        Assert.Multiple(() =>
        {
            Assert.That(saved.Estimate, Is.EqualTo(800));
            Assert.That(saved.DecisionAt, Is.Not.Null);
            Assert.That(saved.DiagnosedAt, Is.Not.Null);
            Assert.That(saved.IssuedAt, Is.Not.Null);
            Assert.That(saved.History.OrderBy(x => x.Id).Select(x => x.To), Is.EqualTo(new[]
            {
                OrderStatus.Accepted, OrderStatus.Diagnosing, OrderStatus.AwaitingApproval, OrderStatus.InRepair, OrderStatus.Ready, OrderStatus.Issued
            }));
        });
    }

    [Test]
    [Property("Jira", "KAN-11 KAN-20 KAN-27")]
    public void EmployeesSignInAndSeeAssignedOrders()
    {
        var staff = new StaffService();
        var admin = staff.Bootstrap("root", "Администратор", "Учебный пароль 1");
        Assert.Throws<InvalidOperationException>(() => staff.Bootstrap("other", "Другой", "Учебный пароль 2"));
        var adminAccess = new AccessService(admin);
        var tech = staff.AddAccount(adminAccess, "tech", "Мастер", "Учебный пароль 3", UserRole.Technician);
        var second = staff.AddAccount(adminAccess, "tech2", "Мастер 2", "Учебный пароль 4", UserRole.Technician);
        Assert.Throws<InvalidOperationException>(() => staff.SignIn("tech", "неверный пароль"));
        Assert.Throws<InvalidOperationException>(() => staff.AddAccount(adminAccess, "TECH", "Дубль", "Учебный пароль 5", UserRole.Technician));
        var techAccess = new AccessService(staff.SignIn("TECH", "Учебный пароль 3"));
        Assert.Throws<InvalidOperationException>(() => techAccess.CurrentRole = UserRole.Administrator);
        Assert.Throws<InvalidOperationException>(() => staff.AddAccount(techAccess, "other", "Роль", "Учебный пароль 5", UserRole.Administrator));
        var order = NewOrder();
        NewOrder();
        _orders.Assign(order.Id, tech.Id);
        var techOrders = new OrderService(techAccess);
        Assert.That(techOrders.GetOrders(assignedOnly: true).Single().Technician!.Name, Is.EqualTo("Мастер"));
        _orders.Assign(order.Id, second.Id);
        Assert.That(techOrders.GetOrders(assignedOnly: true), Is.Empty);
        Assert.That(Find(order.Id).TechnicianId, Is.EqualTo(second.Id));
    }

    [Test]
    [Property("Jira", "KAN-13 KAN-14 KAN-15 KAN-16 KAN-25")]
    public void EditingWorksAndReversingUsageRecalculateTotal()
    {
        var order = NewOrder();
        _inventory.AddPart("Диск SSD", "SSD1", 3, 200);
        var part = _inventory.GetParts("диск").Single();
        Assert.Throws<ArgumentException>(() => _inventory.SavePart(part.Id, part.Name, part.Article, -1, 200));
        _inventory.SavePart(part.Id, "SSD 512 ГБ", part.Article, 3, 200);
        Assert.That(_inventory.GetParts("512").Single().Id, Is.EqualTo(part.Id));
        Assert.Throws<InvalidOperationException>(() => _inventory.UsePart(order.Id, part.Id, 1));
        _orders.SaveDiagnosis(order.Id, "Диск", "Заменить");
        _orders.Approve(order.Id);
        _orders.AddWork(order.Id, "Монтаж", 500);
        var work = Find(order.Id).Works.Single();
        _orders.EditWork(order.Id, work.Id, "Замена SSD", 600);
        _inventory.UsePart(order.Id, part.Id, 2);
        Assert.Throws<InvalidOperationException>(() => _inventory.UsePart(order.Id, part.Id, 2));
        var spent = Find(order.Id);
        Assert.That((spent.Total, _inventory.GetParts().Single().Stock), Is.EqualTo((1000m, 1)));
        Assert.That(spent.Works.Single().PerformedAt, Is.Not.Null);
        Assert.That(spent.Works.Single().PerformedBy, Is.EqualTo(_access.EmployeeName));
        _inventory.CancelUsage(order.Id, spent.Parts.Single().Id);
        Assert.That((Find(order.Id).Total, _inventory.GetParts().Single().Stock), Is.EqualTo((600m, 3)));
    }

    [Test]
    public void OrderPartSelectionUsesTheFullCatalogAndUpdatesTheOrder()
    {
        var order = NewOrder();
        _orders.SaveDiagnosis(order.Id, "Диск", "Заменить");
        _orders.Approve(order.Id);
        _inventory.AddPart("Диск SSD", "SSD1", 3, 200);
        _inventory.AddPart("Адаптер", "ADAPTER", 4, 500);
        var model = new MainViewModel { PartSearch = "ADAPTER" };
        model.CurrentRole = model.Roles.Single(x => x.Role == UserRole.Technician);
        model.SelectedOrder = model.OrderItems.Single();
        model.SelectedPart = model.PartItems.Single();
        model.UsePartCommand.Execute(null);
        Assert.That(model.SelectedOrder.Parts, Is.Empty);

        model.SelectedOrderPart = model.OrderPartItems.Single(x => x.Article == "SSD1");
        model.QuantityInput = "2";
        model.UsePartCommand.Execute(null);

        Assert.That(model.SelectedOrder.Parts.Single().PartName, Is.EqualTo("Диск SSD"));
        Assert.That(model.SelectedOrder.Total, Is.EqualTo(400m));
        Assert.That(model.SelectedOrderPart?.Stock, Is.EqualTo(1));
        Assert.That(model.PartItems.Single().Stock, Is.EqualTo(4));
    }

    [Test]
    [Property("Jira", "KAN-17 KAN-19 KAN-21 KAN-26 KAN-28")]
    public void DocumentsRatesAndSummaryUseSavedAmounts()
    {
        _catalog.SaveRate(null, "Диагностика", 500);
        var rate = _catalog.Rates().Single();
        var order = _orders.Create("Анна", "123", "Ноутбук", "X", "ABC", "Не работает", rateId: rate.Id);
        _catalog.SaveRate(rate.Id, "Диагностика", 750);
        Assert.That(Find(order.Id).Estimate, Is.EqualTo(500));
        var documents = new DocumentService(_access);
        documents.SaveCompany("Учебный сервис", "Учебный адрес", "1234567890", "", "");
        Assert.That(documents.Preview(order.Id, OrderDocumentKind.Intake, new()).Customer, Is.EqualTo("Анна"));
        Assert.Throws<InvalidOperationException>(() => documents.Preview(order.Id, OrderDocumentKind.Completion, new()));
        Complete(order);
        var saved = Find(order.Id);
        var final = documents.Preview(saved.Id, OrderDocumentKind.Completion, new());
        Assert.That(final.Sections.SelectMany(x => x.Lines), Has.Some.Contains("Дата выдачи"));
        Assert.That(final.Sections.SelectMany(x => x.Lines), Has.Some.Contains("Итого"));
        var service = new SummaryService();
        Assert.That(service.GetSummary(DateTime.Today, DateTime.Today), Is.EqualTo(new SummaryResult(1, 0, 0, 0, 1, 500)));
        Assert.That(service.GetSummary(DateTime.Today.AddDays(1)), Is.EqualTo(new SummaryResult(0, 0, 0, 0, 0, 0)));
        Assert.Throws<ArgumentException>(() => service.GetSummary(DateTime.Today, DateTime.Today.AddDays(-1)));
    }

    [Test]
    [Property("Jira", "KAN-6 KAN-8 KAN-10 KAN-18 KAN-27")]
    public void UserCommandsDriveOrderThroughDecision()
    {
        var view = new MainViewModel();
        view.CustomerInput = "Тестовый клиент";
        view.DeviceTypeInput = "Ноутбук";
        view.ProblemInput = "Не включается";
        view.CreateOrderCommand.Execute(null);
        Assert.That(view.SelectedOrder?.Status, Is.EqualTo(OrderStatus.Accepted));
        Assert.That(view.CanRecordDecision, Is.False);
        view.CurrentRole = view.Roles.Single(x => x.Role == UserRole.Technician);
        view.DiagnosisInput = "Сбой накопителя";
        view.WorkPlanInput = "Установка SSD";
        view.SaveDiagnosisCommand.Execute(null);
        Assert.That(view.SelectedOrder?.Status, Is.EqualTo(OrderStatus.AwaitingApproval));
        Assert.That(view.CanRecordDecision, Is.False);
        view.CurrentRole = view.Roles.Single(x => x.Role == UserRole.Receptionist);
        Assert.That(view.CanRecordDecision, Is.True);
        view.DeclineCommand.Execute(null);
        view.IssueCommand.Execute(null);
        Assert.That(view.SelectedOrder?.Status, Is.EqualTo(OrderStatus.Issued));
    }

    [Test]
    public void LegacyDatabaseUpgradesWithoutLosingOrders()
    {
        var oldPath = Path.Combine(_directory, "legacy.db");
        using (var sqlite = new SqliteConnection($"Data Source={oldPath}"))
        {
            sqlite.Open();
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                CREATE TABLE Customers(Id INTEGER PRIMARY KEY, FullName TEXT, Phone TEXT);
                CREATE TABLE Devices(Id INTEGER PRIMARY KEY, CustomerId INTEGER, Type TEXT, Model TEXT, SerialNumber TEXT);
                CREATE TABLE Orders(Id INTEGER PRIMARY KEY, DeviceId INTEGER, CreatedAt TEXT, Status INTEGER, Problem TEXT,
                    Diagnosis TEXT, WorkPlan TEXT, IsApproved INTEGER NULL);
                CREATE TABLE Works(Id INTEGER PRIMARY KEY, RepairOrderId INTEGER, Description TEXT, Price TEXT);
                CREATE TABLE SpareParts(Id INTEGER PRIMARY KEY, Name TEXT, Article TEXT, Stock INTEGER, Price TEXT);
                CREATE TABLE PartUsages(Id INTEGER PRIMARY KEY, RepairOrderId INTEGER, SparePartId INTEGER, Quantity INTEGER, UnitPrice TEXT);
                INSERT INTO Customers VALUES (1, 'Legacy', '111');
                INSERT INTO Devices VALUES (1, 1, 'ПК', 'X', 'ABC');
                INSERT INTO Orders VALUES (1,1,'2026-10-30',0,'Не включается','','',NULL);
                """;
            command.ExecuteNonQuery();
        }
        Environment.SetEnvironmentVariable("REPAIRDESK_DB_PATH", oldPath);
        using var db = new RepairDbContext();
        db.Initialize();
        db.Initialize();
        _orders.SaveDiagnosis(1, "Диагноз", "План");
        var saved = Find(1);
        Assert.That((saved.CustomerName, saved.Accessories, saved.Status), Is.EqualTo(("Legacy", "", OrderStatus.AwaitingApproval)));
        Assert.That(saved.History.Single().To, Is.EqualTo(OrderStatus.AwaitingApproval));
    }

    [Test]
    [Explicit("Создаёт иллюстрации для отчёта из реальных представлений WPF.")]
    public void RenderDemonstrationScreens()
    {
        var output = Environment.GetEnvironmentVariable("REPAIRDESK_SCREEN_DIR") ?? throw new InvalidOperationException("Set REPAIRDESK_SCREEN_DIR.");
        Directory.CreateDirectory(output);
        var app = Application.Current ?? new App();
        if (app is App repairApp) repairApp.InitializeComponent();
        var order = _orders.Create("Анна Иванова", "0000000000", "Ноутбук", "Учебный", "DEMO-01", "Не загружается", "Блок питания");
        _orders.SaveDiagnosis(order.Id, "Неисправен SSD", "Заменить накопитель");
        _orders.ChangePlan(order.Id, "Замена накопителя", 500);
        Capture(new MainWindow { Title = "RepairDesk — прототип" }, "Заказы", "prototype.png",
            vm => vm.SelectedOrder = vm.OrderItems.Single(), 290);
        var staff = new StaffService();
        var employee = staff.Bootstrap("demo", "Демо-администратор", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
        var technician = staff.AddAccount(new AccessService(employee), "master", "Мастер",
            Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), UserRole.Technician);
        _orders.Assign(order.Id, technician.Id);
        Complete(order, diagnosed: true);
        Capture(new MainWindow(employee), "Заказы", "release-order.png", vm => vm.SelectedOrder = vm.OrderItems.Single());
        Capture(new MainWindow(employee), "Клиенты", "release-clients.png", vm => vm.SelectedCustomer = vm.Customers.Single());
        Capture(new MainWindow(employee), "Сводка", "release-summary.png", vm =>
        {
            vm.SummaryFrom = DateTime.Today;
            vm.SummaryThrough = DateTime.Today;
            vm.RefreshCommand.Execute(null);
        });

        Environment.SetEnvironmentVariable("REPAIRDESK_DB_PATH", Path.Combine(_directory, "prototype-screens.db"));
        var prototype = new MainWindow();
        var model = (MainViewModel)prototype.DataContext;
        model.CustomerInput = "Елена Соколова";
        model.PhoneInput = "0000000000";
        model.DeviceTypeInput = "Ноутбук";
        model.DeviceModelInput = "Учебная модель";
        model.SerialInput = "DEMO-06";
        model.AccessoriesInput = "Адаптер питания";
        model.ProblemInput = "Не загружается";
        Shot("Новый заказ", "lab6-01-intake.png", UserRole.Receptionist);
        model.CreateOrderCommand.Execute(null);
        var demoId = model.SelectedOrder!.Id;
        Assert.That(model.SelectedOrder.Status, Is.EqualTo(OrderStatus.Accepted));
        Shot("Заказы", "lab6-02-accepted.png", UserRole.Receptionist, demoId);

        model.CurrentRole = model.Roles.Single(x => x.Role == UserRole.Technician);
        model.StartDiagnosisCommand.Execute(null);
        model.DiagnosisInput = "Накопитель не определяется";
        model.WorkPlanInput = "Заменить SSD и проверить загрузку системы";
        Shot("Заказы", "lab6-03-diagnosis.png", UserRole.Technician, demoId, 240);
        model.SaveDiagnosisCommand.Execute(null);
        Assert.That(model.SelectedOrder?.Status, Is.EqualTo(OrderStatus.AwaitingApproval));
        Shot("Заказы", "lab6-04-decision.png", UserRole.Receptionist, demoId, 245);
        model.CurrentRole = model.Roles.Single(x => x.Role == UserRole.Receptionist);
        model.ApproveCommand.Execute(null);

        _inventory.AddPart("SSD 512 ГБ", "SSD-DEMO", 3, 900);
        model.CurrentRole = model.Roles.Single(x => x.Role == UserRole.Technician);
        model.WorkDescriptionInput = "Замена SSD и проверка";
        model.WorkPriceInput = "600";
        model.AddWorkCommand.Execute(null);
        model.SelectedOrderPart = model.OrderPartItems.Single();
        model.UsePartCommand.Execute(null);
        Assert.That(model.SelectedOrder?.Total, Is.EqualTo(1500m));
        Assert.That(model.PartItems.Single().Stock, Is.EqualTo(2));
        Shot("Заказы", "lab6-05-work.png", UserRole.Technician, demoId, 630);
        Shot("Запчасти", "lab6-06-stock.png", UserRole.Administrator);

        model.ReadyCommand.Execute(null);
        model.CurrentRole = model.Roles.Single(x => x.Role == UserRole.Receptionist);
        model.IssueCommand.Execute(null);
        Assert.That(model.SelectedOrder?.Status, Is.EqualTo(OrderStatus.Issued));
        Shot("Заказы", "lab6-07-issued.png", UserRole.Receptionist, demoId);

        var refused = _orders.Create("Илья Кузнецов", "0000000000", "ПК", "Учебная модель", "DEMO-07", "Нет изображения");
        _orders.SaveDiagnosis(refused.Id, "Неисправен видеоадаптер", "Замена видеоадаптера");
        _orders.Decline(refused.Id);
        Assert.That(Find(refused.Id).Status, Is.EqualTo(OrderStatus.Declined));
        Shot("Заказы", "lab6-08-declined.png", UserRole.Receptionist, refused.Id);
        Shot("Сводка", "lab6-09-summary.png", UserRole.Administrator);

        void Shot(string tab, string file, UserRole role, int? id = null, double offset = 0)
        {
            Capture(new MainWindow(), tab, file, vm =>
            {
                vm.CurrentRole = vm.Roles.Single(x => x.Role == role);
                if (id is int key) vm.SelectedOrder = vm.OrderItems.Single(x => x.Id == key);
                if (file == "lab6-05-work.png") vm.SelectedOrderPart = vm.OrderPartItems.Single();
                if (file == "lab6-01-intake.png")
                {
                    vm.CustomerInput = model.CustomerInput;
                    vm.PhoneInput = model.PhoneInput;
                    vm.DeviceTypeInput = model.DeviceTypeInput;
                    vm.DeviceModelInput = model.DeviceModelInput;
                    vm.SerialInput = model.SerialInput;
                    vm.AccessoriesInput = model.AccessoriesInput;
                    vm.ProblemInput = model.ProblemInput;
                }
                if (file == "lab6-03-diagnosis.png")
                {
                    vm.DiagnosisInput = model.DiagnosisInput;
                    vm.WorkPlanInput = model.WorkPlanInput;
                }
            }, offset);
        }

        void Capture(MainWindow window, string name, string file, Action<MainViewModel> arrange, double scrollOffset = 0)
        {
            var content = (FrameworkElement)window.Content;
            var tabs = (TabControl)window.FindName("WorkspaceTabs");
            tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(x => Equals(x.Header, name));
            var vm = (MainViewModel)window.DataContext;
            arrange(vm);
            content.DataContext = vm;
            window.Content = null;
            var size = new Size(1180, 780);
            content.Measure(size);
            content.Arrange(new Rect(size));
            content.UpdateLayout();
            if (scrollOffset > 0)
            {
                ((ScrollViewer)window.FindName("OrderDetails")).ScrollToVerticalOffset(scrollOffset);
                content.UpdateLayout();
            }
            var bitmap = new RenderTargetBitmap(1180, 780, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(244, 247, 251)), null, new Rect(size));
                drawing.DrawRectangle(new VisualBrush(content), null, new Rect(size));
            }
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(output, file));
            encoder.Save(stream);
        }
    }

    private RepairOrder NewOrder() => _orders.Create("Клиент", "111", "ПК", "Тест", "SER", "Дефект");
    private RepairOrder Find(int id) => _orders.GetOrders().Single(x => x.Id == id);
    private void Complete(RepairOrder order, bool diagnosed = false)
    {
        if (!diagnosed) _orders.SaveDiagnosis(order.Id, "Сбой", "Работа");
        _orders.Approve(order.Id);
        _orders.AddWork(order.Id, "Выполненная работа", 500);
        _orders.SetReady(order.Id);
        _orders.Issue(order.Id);
    }
}
