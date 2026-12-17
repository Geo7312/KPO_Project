using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using RepairDesk.Data;
using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed record DocumentTerms(
    string DeviceCondition = "",
    string DeviceValue = "",
    string Due = "",
    string Payment = "",
    string Warranty = "",
    string Notes = "");

public sealed record DocumentSection(string Title, string[] Lines, string[]? Columns = null, string[][]? Rows = null);

public sealed record OrderDocument(
    string Title, string Number, DateTime PreparedAt, DocumentSection[] Sections, string Employee, string Customer,
    DocumentTerms Terms);

public sealed class DocumentService(AccessService access)
{
    public CompanyDetails GetCompany()
    {
        RequireDocumentsRole();
        using var db = new RepairDbContext();
        return db.CompanyProfiles.AsNoTracking().SingleOrDefault() ?? new CompanyDetails();
    }

    public void SaveCompany(string name, string address, string taxId, string registration, string phone)
    {
        access.Require(UserRole.Administrator);
        taxId = taxId.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(address) ||
            taxId.Length is not (10 or 12) || !taxId.All(char.IsAsciiDigit))
            throw new ArgumentException("Укажите наименование, адрес и ИНН из 10 или 12 цифр.");
        using var db = new RepairDbContext();
        var company = db.CompanyProfiles.Find(1);
        if (company is null)
        {
            company = new CompanyDetails { Id = 1 };
            db.CompanyProfiles.Add(company);
        }
        company.Name = name.Trim();
        company.Address = address.Trim();
        company.TaxId = taxId;
        company.Registration = registration.Trim();
        company.Phone = phone.Trim();
        db.SaveChanges();
    }

    public OrderDocument? Find(int orderId, OrderDocumentKind kind)
    {
        RequireDocumentsRole();
        using var db = new RepairDbContext();
        return ReadSaved(db, orderId, kind);
    }

    public DocumentTerms? FindDraft(int orderId, OrderDocumentKind kind)
    {
        RequireDocumentsRole();
        using var db = new RepairDbContext();
        var row = FindRow(db, orderId, kind);
        return row is { IsDraft: true } ? JsonSerializer.Deserialize<DocumentTerms>(row.Content) : null;
    }

    public void SaveDraft(int orderId, OrderDocumentKind kind, DocumentTerms terms)
    {
        RequireDocumentsRole();
        using var db = new RepairDbContext();
        using var transaction = db.Database.BeginTransaction();
        var row = FindRow(db, orderId, kind);
        if (row is { IsDraft: false }) throw new InvalidOperationException("Документ уже сохранён в карточке заказа.");
        var preview = Compose(db, orderId, kind, terms);
        row ??= CreateRow(db, orderId, kind);
        row.IsDraft = true;
        row.Content = JsonSerializer.Serialize(preview.Terms);
        db.SaveChanges();
        transaction.Commit();
    }

    public OrderDocument Preview(int orderId, OrderDocumentKind kind, DocumentTerms terms)
    {
        RequireDocumentsRole();
        using var db = new RepairDbContext();
        return ReadSaved(db, orderId, kind) ?? Compose(db, orderId, kind, terms);
    }

    public OrderDocument Archive(int orderId, OrderDocumentKind kind, DocumentTerms terms)
    {
        RequireDocumentsRole();
        using var db = new RepairDbContext();
        using var transaction = db.Database.BeginTransaction();
        var row = FindRow(db, orderId, kind);
        if (row is { IsDraft: false }) return ReadDocument(row);
        if (kind == OrderDocumentKind.Agreement && !db.Orders.Any(x => x.Id == orderId && x.IsApproved == true))
            throw new InvalidOperationException("Сначала зафиксируйте согласие в карточке заказа. До этого можно распечатать бланк для подписания.");
        var document = Compose(db, orderId, kind, terms);
        row ??= CreateRow(db, orderId, kind);
        row.IsDraft = false;
        row.Content = JsonSerializer.Serialize(document);
        db.SaveChanges();
        transaction.Commit();
        return document;
    }

    private void RequireDocumentsRole() => access.Require(UserRole.Receptionist, UserRole.Administrator);

    private static OrderDocument? ReadSaved(RepairDbContext db, int id, OrderDocumentKind kind)
    {
        var row = FindRow(db, id, kind);
        return row is { IsDraft: false } ? ReadDocument(row) : null;
    }

    private static StoredOrderDocument? FindRow(RepairDbContext db, int id, OrderDocumentKind kind) =>
        db.OrderDocuments.SingleOrDefault(x => x.RepairOrderId == id && x.Kind == kind);

    private static StoredOrderDocument CreateRow(RepairDbContext db, int id, OrderDocumentKind kind)
    {
        var row = new StoredOrderDocument { RepairOrderId = id, Kind = kind };
        db.OrderDocuments.Add(row);
        return row;
    }

    private static OrderDocument ReadDocument(StoredOrderDocument row) => JsonSerializer.Deserialize<OrderDocument>(row.Content)
        ?? throw new InvalidOperationException("Не удалось прочитать сохранённый документ.");

    private OrderDocument Compose(RepairDbContext db, int id, OrderDocumentKind kind, DocumentTerms terms)
    {
        var order = db.Orders.AsNoTracking().Include(x => x.Device).ThenInclude(x => x.Customer)
            .Include(x => x.Works).Include(x => x.Parts).ThenInclude(x => x.SparePart)
            .Include(x => x.History).Include(x => x.Technician).AsSplitQuery().SingleOrDefault(x => x.Id == id)
            ?? throw new InvalidOperationException("Заказ не найден.");
        if (kind == OrderDocumentKind.Agreement &&
            (string.IsNullOrWhiteSpace(order.Diagnosis) || order.IsApproved == false ||
            order.Status is OrderStatus.Accepted or OrderStatus.Diagnosing or OrderStatus.Declined))
            throw new InvalidOperationException("Соглашение можно оформить после диагностики по заказу без отказа клиента.");
        if (kind == OrderDocumentKind.Completion && order.Status != OrderStatus.Issued)
            throw new InvalidOperationException("Итоговый акт доступен после оформления выдачи.");
        var company = db.CompanyProfiles.AsNoTracking().SingleOrDefault()
            ?? throw new InvalidOperationException("Администратору нужно заполнить реквизиты в разделе «Компания».");
        if (kind == OrderDocumentKind.Completion && string.IsNullOrWhiteSpace(terms.Warranty))
        {
            var agreement = ReadSaved(db, id, OrderDocumentKind.Agreement);
            if (agreement is not null) terms = terms with { Warranty = agreement.Terms.Warranty };
        }

        var representative = $"{access.EmployeeName} ({(access.CurrentRole == UserRole.Administrator ? "администратор" : "приёмщик")})";
        var sections = new List<DocumentSection>
        {
            new("Стороны", [
                $"Исполнитель: {company.Name}. ИНН {company.TaxId}",
                $"Адрес: {company.Address}",
                .. Optional("Регистрация (ОГРН или ОГРНИП)", company.Registration),
                .. Optional("Телефон исполнителя", company.Phone),
                $"Представитель исполнителя: {representative}",
                $"Заказчик: {order.CustomerName}",
                .. Optional("Телефон заказчика", order.Device.Customer.Phone)
            ]),
            new("Устройство и заказ", [
                $"Заказ {order.Number}. Дата приёма: {Date(order.CreatedAt)}",
                $"Устройство: {order.DeviceName}",
                $"Серийный номер: {ValueOrDash(order.Device.SerialNumber)}",
                $"Комплектность: {ValueOrDash(order.Accessories)}",
                $"Заявленная неисправность: {order.Problem}"
            ])
        };
        var (title, suffix) = kind switch
        {
            OrderDocumentKind.Intake => ("Договор приёма устройства", "П"),
            OrderDocumentKind.Agreement => ("Соглашение на ремонт", "С"),
            OrderDocumentKind.Completion => ("Акт выдачи и отчёт о работах", "В"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        switch (kind)
        {
            case OrderDocumentKind.Intake:
                sections.Add(new("Условия передачи", [
                    "Заказчик передаёт устройство исполнителю для диагностики и подготовки предложения по ремонту.",
                    "Перечень и стоимость ремонтных работ согласуются с заказчиком после диагностики.",
                    .. Optional("Внешнее состояние при приёме", terms.DeviceCondition),
                    .. Optional("Оценочная стоимость устройства, ₽", terms.DeviceValue),
                    .. Optional("Срок диагностики", terms.Due),
                    .. Optional("Стоимость диагностики, оплата или аванс", terms.Payment)
                ]));
                break;
            case OrderDocumentKind.Agreement:
                sections.Add(new("Диагностика и согласование", [
                    $"Дата диагностики: {Date(order.DiagnosedAt)}",
                    $"Заключение: {order.Diagnosis}",
                    $"План: {order.WorkPlan}",
                    order.IsApproved == true
                        ? $"Согласие в карточке заказа: {Date(order.DecisionAt)}"
                        : "Решение заказчика подлежит фиксации после подписания.",
                    .. Optional("Срок ремонта", terms.Due),
                    .. Optional("Условия оплаты или аванс", terms.Payment),
                    .. Optional("Гарантийные условия", terms.Warranty),
                    "Дополнительные работы и изменение стоимости согласуются с заказчиком."
                ]));
                var plan = db.PlannedWorks.AsNoTracking().Where(x => x.RepairOrderId == id).OrderBy(x => x.Id).ToList();
                if (plan.Count > 0)
                    sections.Add(new("Позиции сметы", [], ["Позиция", "Стоимость"],
                        plan.Select(x => new[] { x.Description, Money(x.Price) }).ToArray()));
                sections.Add(new("Предварительная стоимость", [
                    plan.Count > 0 || order.Estimate != 0 ? Money(order.Estimate) : "Сумма сметы в заказе не указана."
                ]));
                break;
            case OrderDocumentKind.Completion:
                AddCompletion(sections, order, terms);
                break;
        }
        if (!string.IsNullOrWhiteSpace(terms.Notes))
            sections.Add(new("Примечания", [terms.Notes.Trim()]));
        return new OrderDocument(title, $"{order.Number}-{suffix}", DateTime.Now, sections.ToArray(), representative, order.CustomerName, terms);
    }

    private static void AddCompletion(List<DocumentSection> sections, RepairOrder order, DocumentTerms terms)
    {
        var ready = order.History.FirstOrDefault(x => x.To == OrderStatus.Ready);
        sections.Add(new("Результат и передача устройства", [
            order.IsApproved == false ? "Ремонт не выполнялся. Устройство возвращено после отказа заказчика." : "Устройство выдано заказчику.",
            .. Optional("Диагностика", order.Diagnosis),
            .. Optional("Мастер", order.Technician?.Name ?? ""),
            .. Optional("Ремонт завершён", ready is null ? "" : Date(ready.ChangedAt)),
            $"Дата выдачи: {Date(order.IssuedAt)}"
        ]));
        if (order.Works.Count > 0)
            sections.Add(new("Выполненные работы", [], ["Работа", "Исполнитель", "Дата", "Стоимость"],
                order.Works.OrderBy(x => x.Id).Select(x => new[] { x.Description, ValueOrDash(x.PerformedBy), Date(x.PerformedAt), Money(x.Price) }).ToArray()));
        else
            sections.Add(new("Выполненные работы", ["Позиции в заказе отсутствуют."]));
        if (order.Parts.Count > 0)
            sections.Add(new("Установленные детали", [], ["Деталь", "Кол-во", "Цена", "Сумма"],
                order.Parts.OrderBy(x => x.Id).Select(x => new[] { x.PartName, x.Quantity.ToString(), Money(x.UnitPrice), Money(x.Sum) }).ToArray()));
        else
            sections.Add(new("Установленные детали", ["Позиции в заказе отсутствуют."]));
        sections.Add(new("Итоговый расчёт", [
            $"Работы: {Money(order.Works.Sum(x => x.Price))}",
            $"Детали: {Money(order.Parts.Sum(x => x.Sum))}",
            $"Итого: {Money(order.Total)}",
            .. Optional("Оплата или аванс", terms.Payment),
            .. Optional("Гарантийные условия", terms.Warranty)
        ]));
    }

    private static string[] Optional(string label, string value) =>
        string.IsNullOrWhiteSpace(value) ? [] : [$"{label}: {value.Trim()}"];
    private static string ValueOrDash(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;
    private static string Date(DateTime? date) => date?.ToString("dd.MM.yyyy HH:mm") ?? "не указана";
    private static string Money(decimal amount) => $"{amount:N2} ₽";
}
