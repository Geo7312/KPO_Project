using Microsoft.EntityFrameworkCore;
using RepairDesk.Data;
using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed class OrderService(AccessService access)
{
    public List<RepairOrder> GetOrders(string search = "", OrderStatus? status = null, bool assignedOnly = false)
    {
        using var db = new RepairDbContext();
        var query = db.Orders.AsNoTracking().Include(x => x.Device).ThenInclude(x => x.Customer)
            .Include(x => x.Works).Include(x => x.Parts).ThenInclude(x => x.SparePart)
            .Include(x => x.Technician).Include(x => x.History.OrderByDescending(y => y.Id)).AsSplitQuery();
        if (status.HasValue) query = query.Where(x => x.Status == status);
        if (assignedOnly && access.EmployeeId is int employeeId) query = query.Where(x => x.TechnicianId == employeeId);
        return query.OrderByDescending(x => x.Id).AsEnumerable()
            .Where(x => new[] { x.Number, x.CustomerName, x.DeviceName, x.Device.SerialNumber }
                .Any(value => value.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase))).ToList();
    }

    public RepairOrder Create(string customer, string phone, string type, string model, string serial, string problem,
        string accessories = "", int? deviceId = null, int? rateId = null)
    {
        access.Require(UserRole.Receptionist, UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(problem) ||
            (deviceId is null && (string.IsNullOrWhiteSpace(customer) || string.IsNullOrWhiteSpace(type))))
            throw new ArgumentException("Укажите клиента, тип устройства и описание неисправности.");
        using var db = new RepairDbContext();
        var device = deviceId is int existing
            ? db.Devices.Find(existing) ?? throw new InvalidOperationException("Устройство не найдено.")
            : new Device
            {
                Customer = new Customer { FullName = customer.Trim(), Phone = phone.Trim() },
                Type = type.Trim(),
                Model = model.Trim(),
                SerialNumber = serial.Trim()
            };
        var order = new RepairOrder { Device = device, Problem = problem.Trim(), Accessories = accessories.Trim() };
        order.History.Add(new OrderTransition { To = OrderStatus.Accepted, ChangedAt = order.CreatedAt, EmployeeName = access.EmployeeName });
        db.Orders.Add(order);
        if (rateId is int rateKey)
        {
            var rate = db.Rates.Find(rateKey) ?? throw new InvalidOperationException("Услуга не найдена.");
            order.Estimate = rate.Price;
            order.WorkPlan = rate.Name;
            using var transaction = db.Database.BeginTransaction();
            db.SaveChanges();
            db.PlannedWorks.Add(new PlannedWork { RepairOrderId = order.Id, Description = rate.Name, Price = rate.Price });
            db.SaveChanges();
            transaction.Commit();
            return order;
        }
        db.SaveChanges();
        return order;
    }

    public void StartDiagnosis(int id)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        using var db = new RepairDbContext();
        var order = db.Orders.Find(id) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status != OrderStatus.Accepted) throw new InvalidOperationException("Начать диагностику можно для принятого заказа.");
        ChangeStatus(order, OrderStatus.Diagnosing);
        db.SaveChanges();
    }

    public void SaveDiagnosis(int id, string diagnosis, string plan)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(diagnosis) || string.IsNullOrWhiteSpace(plan))
            throw new ArgumentException("Укажите результат диагностики и план работ.");
        using var db = new RepairDbContext();
        var order = db.Orders.Find(id) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status is not (OrderStatus.Accepted or OrderStatus.Diagnosing or OrderStatus.AwaitingApproval))
            throw new InvalidOperationException("Для завершённого заказа диагностика закрыта.");
        order.Diagnosis = diagnosis.Trim();
        order.WorkPlan = plan.Trim();
        order.DiagnosedAt = DateTime.Now;
        ChangeStatus(order, OrderStatus.AwaitingApproval);
        db.SaveChanges();
    }

    public void Approve(int id)
    {
        access.Require(UserRole.Receptionist, UserRole.Administrator);
        using var db = new RepairDbContext();
        var order = db.Orders.Find(id) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status != OrderStatus.AwaitingApproval)
            throw new InvalidOperationException("Сначала сохраните диагностику и план работ.");
        order.IsApproved = true;
        order.DecisionAt = DateTime.Now;
        ChangeStatus(order, OrderStatus.InRepair);
        db.SaveChanges();
    }

    public void Decline(int id)
    {
        access.Require(UserRole.Receptionist, UserRole.Administrator);
        using var db = new RepairDbContext();
        var order = db.Orders.Find(id) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status != OrderStatus.AwaitingApproval)
            throw new InvalidOperationException("Сначала сохраните диагностику и план работ.");
        order.IsApproved = false;
        order.DecisionAt = DateTime.Now;
        ChangeStatus(order, OrderStatus.Declined);
        db.SaveChanges();
    }

    public void SetReady(int id)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        using var db = new RepairDbContext();
        var order = db.Orders.Find(id) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status != OrderStatus.InRepair)
            throw new InvalidOperationException("Закончить можно только согласованный ремонт.");
        ChangeStatus(order, OrderStatus.Ready);
        db.SaveChanges();
    }

    public void Issue(int id)
    {
        access.Require(UserRole.Receptionist, UserRole.Administrator);
        using var db = new RepairDbContext();
        var order = db.Orders.Find(id) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status is not (OrderStatus.Ready or OrderStatus.Declined))
            throw new InvalidOperationException("Выдать можно готовое устройство или устройство после отказа от ремонта.");
        order.IssuedAt = DateTime.Now;
        ChangeStatus(order, OrderStatus.Issued);
        db.SaveChanges();
    }

    public void AddWork(int id, string description, decimal price)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(description) || price < 0)
            throw new ArgumentException("Укажите работу и неотрицательную цену.");
        using var db = new RepairDbContext();
        var order = db.Orders.Find(id) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status != OrderStatus.InRepair)
            throw new InvalidOperationException("Работы добавляются после согласования ремонта.");
        db.Works.Add(new RepairWork
        {
            RepairOrderId = id,
            Description = description.Trim(),
            Price = price,
            PerformedBy = access.EmployeeName,
            PerformedAt = DateTime.Now
        });
        db.SaveChanges();
    }

    public void EditWork(int orderId, int workId, string description, decimal price)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        if (string.IsNullOrWhiteSpace(description) || price < 0) throw new ArgumentException("Укажите работу и неотрицательную цену.");
        using var db = new RepairDbContext();
        var order = db.Orders.Find(orderId) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status != OrderStatus.InRepair) throw new InvalidOperationException("Исправление доступно во время ремонта.");
        var work = db.Works.SingleOrDefault(x => x.Id == workId && x.RepairOrderId == orderId)
            ?? throw new InvalidOperationException("Работа не найдена.");
        work.Description = description.Trim();
        work.Price = price;
        db.SaveChanges();
    }

    public void Assign(int orderId, int employeeId)
    {
        access.Require(UserRole.Receptionist, UserRole.Administrator);
        using var db = new RepairDbContext();
        var order = db.Orders.Find(orderId) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status == OrderStatus.Issued) throw new InvalidOperationException("Заказ уже выдан.");
        if (db.Employees.Find(employeeId)?.Role != UserRole.Technician) throw new InvalidOperationException("Выберите мастера.");
        order.TechnicianId = employeeId;
        db.SaveChanges();
    }

    public List<PlannedWork> GetPlan(int orderId)
    {
        using var db = new RepairDbContext();
        return db.PlannedWorks.AsNoTracking().Where(x => x.RepairOrderId == orderId).OrderBy(x => x.Id).ToList();
    }

    public void ChangePlan(int orderId, string description, decimal price, int? removeId = null)
    {
        access.Require(UserRole.Technician, UserRole.Administrator);
        using var db = new RepairDbContext();
        using var tx = db.Database.BeginTransaction();
        var order = db.Orders.Find(orderId) ?? throw new InvalidOperationException("Заказ не найден.");
        if (order.Status is not (OrderStatus.Accepted or OrderStatus.Diagnosing or OrderStatus.AwaitingApproval))
            throw new InvalidOperationException("После решения клиента предварительный расчёт зафиксирован.");
        var items = db.PlannedWorks.Where(x => x.RepairOrderId == orderId).ToList();
        if (removeId is int key)
        {
            var item = items.SingleOrDefault(x => x.Id == key) ?? throw new InvalidOperationException("Позиция не найдена.");
            items.Remove(item);
            db.PlannedWorks.Remove(item);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(description) || price < 0) throw new ArgumentException("Укажите работу и неотрицательную цену.");
            var item = new PlannedWork { RepairOrderId = orderId, Description = description.Trim(), Price = price };
            items.Add(item);
            db.PlannedWorks.Add(item);
        }
        order.Estimate = items.Sum(x => x.Price);
        db.SaveChanges();
        tx.Commit();
    }

    private void ChangeStatus(RepairOrder order, OrderStatus next)
    {
        if (order.Status == next) return;
        order.History.Add(new OrderTransition { From = order.Status, To = next, ChangedAt = DateTime.Now, EmployeeName = access.EmployeeName });
        order.Status = next;
    }
}
