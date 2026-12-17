using Microsoft.EntityFrameworkCore;
using RepairDesk.Data;
using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed class InventoryService(AccessService access)
{
    public List<SparePart> GetParts(string search = "")
    {
        using var db = new RepairDbContext();
        return db.SpareParts.AsNoTracking().OrderBy(x => x.Name).AsEnumerable()
            .Where(x => x.Name.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase)
                || x.Article.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    public void AddPart(string name, string article, int stock, decimal price) => SavePart(null, name, article, stock, price);

    public void SavePart(int? id, string name, string article, int stock, decimal price)
    {
        access.Require(UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(article) || stock < 0 || price < 0)
            throw new ArgumentException("Укажите наименование, артикул, неотрицательные остаток и цену.");
        using var db = new RepairDbContext();
        if (db.SpareParts.Any(x => x.Article == article.Trim() && x.Id != id))
            throw new InvalidOperationException("Запчасть с таким артикулом уже существует.");
        var item = id is int key ? db.SpareParts.Find(key) ?? throw new InvalidOperationException("Запчасть не найдена.") : new SparePart();
        item.Name = name.Trim();
        item.Article = article.Trim();
        item.Stock = stock;
        item.Price = price;
        if (id is null) db.SpareParts.Add(item);
        db.SaveChanges();
    }

    public void UsePart(int orderId, int partId, int quantity)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        if (quantity <= 0) throw new ArgumentException("Количество должно быть больше нуля.");
        using var db = new RepairDbContext();
        using var transaction = db.Database.BeginTransaction();
        var order = db.Orders.Find(orderId) ?? throw new InvalidOperationException("Заказ не найден.");
        var part = db.SpareParts.Find(partId) ?? throw new InvalidOperationException("Запчасть не найдена.");
        if (order.Status != OrderStatus.InRepair)
            throw new InvalidOperationException("Списание возможно только во время ремонта.");
        if (part.Stock < quantity) throw new InvalidOperationException("Недостаточно деталей на складе.");
        part.Stock -= quantity;
        db.PartUsages.Add(new PartUsage { RepairOrderId = orderId, SparePartId = partId, Quantity = quantity, UnitPrice = part.Price });
        db.SaveChanges();
        transaction.Commit();
    }

    public void CancelUsage(int orderId, int usageId)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        using var db = new RepairDbContext();
        using var tx = db.Database.BeginTransaction();
        if (db.Orders.Find(orderId)?.Status != OrderStatus.InRepair)
            throw new InvalidOperationException("Отмена списания доступна во время ремонта.");
        var usage = db.PartUsages.Include(x => x.SparePart).SingleOrDefault(x => x.Id == usageId && x.RepairOrderId == orderId)
            ?? throw new InvalidOperationException("Списание не найдено.");
        usage.SparePart.Stock = checked(usage.SparePart.Stock + usage.Quantity);
        db.PartUsages.Remove(usage);
        db.SaveChanges();
        tx.Commit();
    }
}
