using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using RepairDesk.Data;
using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed class StaffService
{
    private const int Iterations = 600_000;

    public bool HasAccounts()
    {
        using var db = new RepairDbContext();
        return db.Employees.Any();
    }

    public Employee Bootstrap(string login, string name, string password)
    {
        using var db = new RepairDbContext();
        using var transaction = db.Database.BeginTransaction();
        if (db.Employees.Any()) throw new InvalidOperationException("Первый администратор уже создан.");
        var employee = Add(db, login, name, password, UserRole.Administrator);
        transaction.Commit();
        return employee;
    }

    public Employee AddAccount(AccessService access, string login, string name, string password, UserRole role)
    {
        access.Require(UserRole.Administrator);
        using var db = new RepairDbContext();
        return Add(db, login, name, password, role);
    }

    public Employee SignIn(string login, string password)
    {
        using var db = new RepairDbContext();
        var employee = db.Employees.SingleOrDefault(x => x.Login == login.Trim().ToLowerInvariant());
        if (employee is not null)
        {
            var stored = Convert.FromBase64String(employee.PasswordHash);
            var hash = Rfc2898DeriveBytes.Pbkdf2(password, stored[..16], Iterations, HashAlgorithmName.SHA256, 32);
            if (CryptographicOperations.FixedTimeEquals(stored.AsSpan(16), hash)) return employee;
        }
        throw new InvalidOperationException("Неверный логин или пароль.");
    }

    public List<Employee> Technicians()
    {
        using var db = new RepairDbContext();
        return db.Employees.AsNoTracking().Where(x => x.Role == UserRole.Technician).OrderBy(x => x.Name).ToList();
    }

    private static Employee Add(RepairDbContext db, string login, string name, string password, UserRole role)
    {
        login = login.Trim().ToLowerInvariant();
        if (login.Length == 0 || string.IsNullOrWhiteSpace(name) || password.Length < 8 || !Enum.IsDefined(role))
            throw new ArgumentException("Укажите логин, имя, роль и пароль длиной от 8 символов.");
        if (db.Employees.Any(x => x.Login == login)) throw new InvalidOperationException("Логин уже занят.");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var employee = new Employee { Login = login, Name = name.Trim(), Role = role, PasswordHash = Convert.ToBase64String([.. salt, .. hash]) };
        db.Employees.Add(employee);
        db.SaveChanges();
        return employee;
    }
}
