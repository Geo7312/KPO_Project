using System.IO;
using System.Windows.Input;
using Microsoft.Win32;
using RepairDesk.Domain;
using RepairDesk.Services;

namespace RepairDesk.ViewModels;

public sealed record StatusOption(OrderStatus? Status, string Title);
public sealed record DeviceOption(int Id, string CustomerName, string Phone, string Type, string Model, string SerialNumber)
{
    public string Title => $"{CustomerName} — {Type} {Model} ({SerialNumber})";
}

public sealed partial class MainViewModel
{
    private CatalogService _catalog = null!;
    private readonly StaffService _staff = new();
    public bool IsPrototype => _access.EmployeeId is null;
    public string EmployeeName => _access.EmployeeName;
    public bool CanAdminister => _access.CurrentRole == UserRole.Administrator;
    public bool IsTechnician => _access.CurrentRole == UserRole.Technician;
    public string OrderSearch { get; set; } = "";
    public string PartSearch { get; set; } = "";
    public string CustomerSearch { get; set; } = "";
    public bool AssignedOnly { get; set; }
    public StatusOption? StatusFilter { get; set; }
    public IReadOnlyList<StatusOption> StatusOptions { get; } =
        [new(null, "Все статусы"), .. Enum.GetValues<OrderStatus>().Select(x => new StatusOption(x, new RepairOrder { Status = x }.StatusName))];
    public string AccessoriesInput { get; set; } = "";
    public IReadOnlyList<Customer> Customers { get; private set; } = [];
    public IReadOnlyList<Device> CustomerDevices => SelectedCustomer?.Devices ?? [];
    public IReadOnlyList<DeviceOption> DevicesForOrder { get; private set; } = [];
    private DeviceOption? _existingDevice;
    public DeviceOption? ExistingDevice
    {
        get => _existingDevice;
        set
        {
            if (ReferenceEquals(_existingDevice, value)) return;
            _existingDevice = value;
            CustomerInput = value?.CustomerName ?? "";
            PhoneInput = value?.Phone ?? "";
            DeviceTypeInput = value?.Type ?? "";
            DeviceModelInput = value?.Model ?? "";
            SerialInput = value?.SerialNumber ?? "";
            Raise();
            Raise(nameof(HasExistingDevice));
            Raise(nameof(CustomerInput));
            Raise(nameof(PhoneInput));
            Raise(nameof(DeviceTypeInput));
            Raise(nameof(DeviceModelInput));
            Raise(nameof(SerialInput));
        }
    }

    public bool HasExistingDevice => ExistingDevice is not null;
    public ICommand ClearExistingDeviceCommand { get; private set; } = null!;
    public string ClientName { get; set; } = "";
    public string ClientPhone { get; set; } = "";
    public string ClientDeviceType { get; set; } = "";
    public string ClientDeviceModel { get; set; } = "";
    public string ClientDeviceSerial { get; set; } = "";
    public string PlanDescription { get; set; } = "";
    public string PlanPrice { get; set; } = "";
    public List<PlannedWork> PlanItems => SelectedOrder is { } order ? _orders.GetPlan(order.Id) : [];
    public PlannedWork? SelectedPlan { get; set; }
    public PartUsage? SelectedUsage { get; set; }
    public RepairWork? SelectedWork { get; set; }
    public IReadOnlyList<Employee> Technicians { get; private set; } = [];
    public Employee? SelectedTechnician { get; set; }
    public DateTime? SummaryFrom { get; set; }
    public DateTime? SummaryThrough { get; set; }
    public IReadOnlyList<ServiceRate> Rates { get; private set; } = [];
    public ServiceRate? RateForOrder { get; set; }
    public string RateName { get; set; } = "";
    public string RatePrice { get; set; } = "";
    public string EmployeeLoginInput { get; set; } = "";
    public string EmployeeNameInput { get; set; } = "";
    public RoleOption? EmployeeRoleInput { get; set; }
    public ICommand SearchCustomersCommand { get; private set; } = null!;
    public ICommand AddCustomerCommand { get; private set; } = null!;
    public ICommand EditCustomerCommand { get; private set; } = null!;
    public ICommand AddDeviceCommand { get; private set; } = null!;
    public ICommand EditDeviceCommand { get; private set; } = null!;
    public ICommand AddRateCommand { get; private set; } = null!;
    public ICommand EditRateCommand { get; private set; } = null!;
    public ICommand AssignCommand { get; private set; } = null!;
    public ICommand StartDiagnosisCommand { get; private set; } = null!;
    public ICommand AddPlanCommand { get; private set; } = null!;
    public ICommand RemovePlanCommand { get; private set; } = null!;
    public ICommand EditWorkCommand { get; private set; } = null!;
    public ICommand EditPartCommand { get; private set; } = null!;
    public ICommand CancelUsageCommand { get; private set; } = null!;
    public ICommand PrintIssueCommand { get; private set; } = null!;
    public ICommand SaveReceiptCommand { get; private set; } = null!;
    public ICommand SaveIssueCommand { get; private set; } = null!;

    private Customer? _selectedCustomer;
    public Customer? SelectedCustomer
    {
        get => _selectedCustomer;
        set
        {
            _selectedCustomer = value;
            ClientName = value?.FullName ?? "";
            ClientPhone = value?.Phone ?? "";
            SelectedDevice = null;
            Raise(); Raise(nameof(ClientName)); Raise(nameof(ClientPhone)); Raise(nameof(CustomerDevices));
        }
    }

    private Device? _selectedDevice;
    public Device? SelectedDevice
    {
        get => _selectedDevice;
        set
        {
            _selectedDevice = value;
            ClientDeviceType = value?.Type ?? "";
            ClientDeviceModel = value?.Model ?? "";
            ClientDeviceSerial = value?.SerialNumber ?? "";
            Raise(); Raise(nameof(ClientDeviceType)); Raise(nameof(ClientDeviceModel)); Raise(nameof(ClientDeviceSerial));
        }
    }

    private ServiceRate? _selectedRate;
    public ServiceRate? SelectedRate
    {
        get => _selectedRate;
        set
        {
            _selectedRate = value;
            Raise();
            if (value is null) return;
            RateName = value.Name;
            RatePrice = value.Price.ToString();
            Raise(nameof(RateName)); Raise(nameof(RatePrice));
        }
    }

    private void InitializeRelease()
    {
        _catalog = new CatalogService(_access);
        StatusFilter = StatusOptions[0];
        SearchCustomersCommand = Bind(RefreshCustomers);
        AddCustomerCommand = Bind(() => StoreCustomer(null));
        EditCustomerCommand = Bind(() => StoreCustomer(Need(SelectedCustomer).Id));
        AddDeviceCommand = Bind(() => StoreDevice(null));
        EditDeviceCommand = Bind(() => StoreDevice(Need(SelectedDevice).Id));
        ClearExistingDeviceCommand = new RelayCommand(() => ExistingDevice = null);
        AddRateCommand = Bind(() => StoreRate(null));
        EditRateCommand = Bind(() => StoreRate(Need(SelectedRate).Id));
        AssignCommand = Bind(() => ChangeOrder(id => _orders.Assign(id, Need(SelectedTechnician).Id)));
        StartDiagnosisCommand = Bind(() => ChangeOrder(_orders.StartDiagnosis));
        AddPlanCommand = Bind(() => ChangeOrder(id => _orders.ChangePlan(id, PlanDescription, ParseMoney(PlanPrice))));
        RemovePlanCommand = Bind(() => ChangeOrder(id => _orders.ChangePlan(id, "", 0, Need(SelectedPlan).Id)));
        EditWorkCommand = Bind(() => ChangeOrder(id => _orders.EditWork(id, Need(SelectedWork).Id, WorkDescriptionInput, ParseMoney(WorkPriceInput))));
        EditPartCommand = Bind(() =>
        {
            _inventory.SavePart(Need(SelectedPart).Id, PartNameInput, PartArticleInput, ParseInt(PartStockInput), ParseMoney(PartPriceInput));
            Refresh();
        });
        CancelUsageCommand = Bind(() => ChangeOrder(id => _inventory.CancelUsage(id, Need(SelectedUsage).Id)));
        PrintIssueCommand = Bind(() => Act(true, false));
        SaveReceiptCommand = Bind(() => Act(false, true));
        SaveIssueCommand = Bind(() => Act(true, true));
        RefreshCustomers();
        RefreshRates();
        RefreshTechnicians();
    }

    public void AddEmployee(string password) => Run(() =>
    {
        _staff.AddAccount(_access, EmployeeLoginInput, EmployeeNameInput, password, Need(EmployeeRoleInput).Role);
        RefreshTechnicians();
    });

    private void RefreshTechnicians() { Technicians = _staff.Technicians(); Raise(nameof(Technicians)); }
    private ICommand Bind(Action action) => new RelayCommand(() => Run(action));
    private static T Need<T>(T? value) where T : class => value ?? throw new InvalidOperationException("Выберите запись в списке.");
    private void StoreCustomer(int? id) { _catalog.SaveCustomer(id, ClientName, ClientPhone); RefreshCustomers(); Refresh(); }
    private void StoreDevice(int? id) { _catalog.SaveDevice(Need(SelectedCustomer).Id, id, ClientDeviceType, ClientDeviceModel, ClientDeviceSerial); RefreshCustomers(); Refresh(); }
    private void StoreRate(int? id) { _catalog.SaveRate(id, RateName, ParseMoney(RatePrice)); RefreshRates(); }
    private void RefreshRates() { Rates = _catalog.Rates(); Raise(nameof(Rates)); }

    private void RefreshCustomers()
    {
        var id = SelectedCustomer?.Id;
        var existingDeviceId = ExistingDevice?.Id;
        Customers = _catalog.Customers(CustomerSearch);
        Raise(nameof(Customers));
        SelectedCustomer = Customers.FirstOrDefault(x => x.Id == id);
        DevicesForOrder = _catalog.Customers()
            .SelectMany(c => c.Devices.Select(d => new DeviceOption(d.Id, c.FullName, c.Phone, d.Type, d.Model, d.SerialNumber))).ToList();
        Raise(nameof(DevicesForOrder));
        ExistingDevice = DevicesForOrder.FirstOrDefault(d => d.Id == existingDeviceId);
    }

    private void Act(bool issue, bool save)
    {
        _access.Require(UserRole.Receptionist, UserRole.Administrator);
        var order = Need(SelectedOrder);
        var lines = DocumentService.Describe(order, issue);
        if (!save) { _documents.Print(order, issue); return; }
        var dialog = new SaveFileDialog { Filter = "Текстовый документ (*.txt)|*.txt", FileName = $"{order.Number}-{(issue ? "выдача" : "приём")}.txt" };
        if (dialog.ShowDialog() == true) File.WriteAllLines(dialog.FileName, lines, new System.Text.UTF8Encoding(true));
    }
}
