using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed class AccessService
{
    public AccessService() { }
    public AccessService(Employee employee)
    {
        EmployeeId = employee.Id;
        EmployeeName = employee.Name;
        _role = employee.Role;
    }

    private UserRole _role = UserRole.Receptionist;
    public int? EmployeeId { get; }
    public string EmployeeName { get; } = "Демонстрационный сотрудник";
    public UserRole CurrentRole
    {
        get => _role;
        set
        {
            if (EmployeeId is not null) throw new InvalidOperationException("Роль определяется учётной записью.");
            _role = value;
        }
    }

    public void Require(params UserRole[] allowed)
    {
        if (!allowed.Contains(CurrentRole))
            throw new InvalidOperationException("Для выбранной роли операция недоступна.");
    }
}
