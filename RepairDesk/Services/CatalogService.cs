using Microsoft.EntityFrameworkCore;
using RepairDesk.Data;
using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed class CatalogService(AccessService access)
{
    public List<Customer> Customers(string search = "")
    {
        using var db = new RepairDbContext();
        return db.Customers.AsNoTracking().Include(x => x.Devices).OrderBy(x => x.FullName).AsEnumerable()
            .Where(x => x.FullName.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase)
                || x.Phone.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public void SaveCustomer(int? id, string name, string phone)
    {
        access.Require(UserRole.Receptionist, UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Введите имя клиента.");
        using var db = new RepairDbContext();
        var item = id is int key ? db.Customers.Find(key) ?? throw new InvalidOperationException("Клиент не найден.") : new Customer();
        item.FullName = name.Trim();
        item.Phone = phone.Trim();
        if (id is null) db.Customers.Add(item);
        db.SaveChanges();
    }

    public void SaveDevice(int customerId, int? id, string type, string model, string serial)
    {
        access.Require(UserRole.Receptionist, UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(type)) throw new ArgumentException("Введите тип устройства.");
        using var db = new RepairDbContext();
        if (db.Customers.Find(customerId) is null) throw new InvalidOperationException("Клиент не найден.");
        var item = id is int key ? db.Devices.SingleOrDefault(x => x.CustomerId == customerId && x.Id == key)
            ?? throw new InvalidOperationException("Устройство клиента не найдено.") : new Device { CustomerId = customerId };
        item.Type = type.Trim();
        item.Model = model.Trim();
        item.SerialNumber = serial.Trim();
        if (id is null) db.Devices.Add(item);
        db.SaveChanges();
    }

    public List<ServiceRate> Rates()
    {
        using var db = new RepairDbContext();
        return db.Rates.AsNoTracking().OrderBy(x => x.Name).ToList();
    }

    public void SaveRate(int? id, string name, decimal price)
    {
        access.Require(UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(name) || price < 0) throw new ArgumentException("Укажите услугу и неотрицательную цену.");
        using var db = new RepairDbContext();
        var item = id is int key ? db.Rates.Find(key) ?? throw new InvalidOperationException("Услуга не найдена.") : new ServiceRate();
        item.Name = name.Trim();
        item.Price = price;
        if (id is null) db.Rates.Add(item);
        db.SaveChanges();
    }
}
