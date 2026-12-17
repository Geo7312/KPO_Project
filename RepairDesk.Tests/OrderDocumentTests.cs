using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Documents;
using Microsoft.Data.Sqlite;
using NUnit.Framework;
using RepairDesk.Data;
using RepairDesk.Domain;
using RepairDesk.Services;
using RepairDesk.Views;

namespace RepairDesk.Tests;

[NonParallelizable]
[Apartment(ApartmentState.STA)]
public sealed class OrderDocumentTests
{
    private string _temp = null!;
    private string? _previousDatabase;
    private AccessService _access = null!;
    private DocumentService _documents = null!;
    private OrderService _orders = null!;

    [SetUp]
    public void SetUp()
    {
        _temp = Directory.CreateTempSubdirectory("repairdesk-docs-").FullName;
        _previousDatabase = Environment.GetEnvironmentVariable("REPAIRDESK_DB_PATH");
        Environment.SetEnvironmentVariable("REPAIRDESK_DB_PATH", Path.Combine(_temp, "test.db"));
        using var db = new RepairDbContext();
        db.Initialize();
        _access = new AccessService { CurrentRole = UserRole.Administrator };
        _documents = new DocumentService(_access);
        _orders = new OrderService(_access);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("REPAIRDESK_DB_PATH", _previousDatabase);
        SqliteConnection.ClearAllPools();
        Directory.Delete(_temp, recursive: true);
    }

    [Test]
    public void IntakeUsesCompanyAndOrderDataAndKeepsSavedSnapshot()
    {
        var order = NewOrder();
        Assert.Throws<InvalidOperationException>(() => _documents.Preview(order.Id, OrderDocumentKind.Intake, new()));
        SaveCompany();
        var intake = _documents.Archive(order.Id, OrderDocumentKind.Intake, new("Царапина", "10000", "до пятницы", "Аванс 300 ₽"));
        Assert.That(intake.Number, Is.EqualTo($"{order.Number}-П"));
        Assert.That(Lines(intake), Has.Some.Contains("Кабель"));
        Assert.That(Lines(intake), Has.Some.Contains("Царапина"));
        var catalog = new CatalogService(_access);
        var customer = catalog.Customers().Single();
        catalog.SaveCustomer(customer.Id, "Другое имя", "222");
        _documents.SaveCompany("Другая компания", "Другой адрес", "1234567890", "", "");
        var saved = _documents.Archive(order.Id, OrderDocumentKind.Intake, new());
        Assert.That(saved.Customer, Is.EqualTo("Анна"));
        Assert.That(saved.PreparedAt, Is.EqualTo(intake.PreparedAt));
        Assert.That(Lines(saved), Has.Some.Contains("Учебный сервис"));
        Assert.That(Lines(saved), Has.Some.Contains("Царапина"));
    }

    [Test]
    public void AgreementCanBePreviewedAfterDiagnosisAndArchivedAfterConsent()
    {
        SaveCompany();
        var order = NewOrder();
        Assert.Throws<InvalidOperationException>(() => _documents.Preview(order.Id, OrderDocumentKind.Agreement, new()));
        _orders.SaveDiagnosis(order.Id, "Неисправен модуль", "Замена");
        _orders.ChangePlan(order.Id, "Установка", 800m);
        var terms = new DocumentTerms(Due: "19 декабря", Warranty: "Срок по соглашению");
        var draft = _documents.Preview(order.Id, OrderDocumentKind.Agreement, terms);
        Assert.That(draft.Sections.Single(x => x.Title == "Позиции сметы").Rows![0][0], Is.EqualTo("Установка"));
        Assert.That(Lines(draft), Has.Some.Contains("после подписания"));
        _documents.SaveDraft(order.Id, OrderDocumentKind.Agreement, terms);
        Assert.That(_documents.Find(order.Id, OrderDocumentKind.Agreement), Is.Null);
        Assert.That(_documents.FindDraft(order.Id, OrderDocumentKind.Agreement), Is.EqualTo(terms));
        Assert.Throws<InvalidOperationException>(() => _documents.Archive(order.Id, OrderDocumentKind.Agreement, terms));
        _orders.Approve(order.Id);
        var saved = _documents.Archive(order.Id, OrderDocumentKind.Agreement, terms);
        Assert.That(Lines(saved), Has.Some.Contains("Согласие в карточке заказа"));
        Assert.That(saved.Terms.Warranty, Is.EqualTo(terms.Warranty));
        Assert.That(_documents.FindDraft(order.Id, OrderDocumentKind.Agreement), Is.Null);
        Assert.Throws<InvalidOperationException>(() => _documents.SaveDraft(order.Id, OrderDocumentKind.Agreement, new()));
    }

    [Test]
    public void CompletionIncludesWorksPartsTotalsAndTwoExportableCopies()
    {
        SaveCompany();
        var order = NewOrder();
        _orders.SaveDiagnosis(order.Id, "Диагноз", "План");
        _orders.Approve(order.Id);
        _documents.Archive(order.Id, OrderDocumentKind.Agreement, new(Warranty: "90 дней"));
        _orders.AddWork(order.Id, "Установка", 500);
        var inventory = new InventoryService(_access);
        inventory.AddPart("Деталь", "A-1", 3, 200);
        inventory.UsePart(order.Id, inventory.GetParts().Single().Id, 2);
        _orders.SetReady(order.Id);
        Assert.Throws<InvalidOperationException>(() => _documents.Archive(order.Id, OrderDocumentKind.Completion, new()));
        _orders.Issue(order.Id);
        var result = _documents.Archive(order.Id, OrderDocumentKind.Completion, new());
        Assert.That(result.Sections.Single(x => x.Title == "Выполненные работы").Rows![0][0], Is.EqualTo("Установка"));
        Assert.That(result.Sections.Single(x => x.Title == "Установленные детали").Rows![0][1], Is.EqualTo("2"));
        Assert.That(Lines(result), Has.Some.Contains($"Итого: {900m:N2} ₽"));
        Assert.That(result.Terms.Warranty, Is.EqualTo("90 дней"));

        foreach (var recipient in new[] { "Экземпляр заказчика", "Экземпляр исполнителя" })
        {
            var document = OrderDocumentLayout.Create(result, recipient);
            using var file = new MemoryStream();
            new TextRange(document.ContentStart, document.ContentEnd).Save(file, DataFormats.Rtf);
            file.Position = 0;
            var copy = new FlowDocument();
            var read = new TextRange(copy.ContentStart, copy.ContentEnd);
            read.Load(file, DataFormats.Rtf);
            Assert.That(read.Text, Does.Contain(recipient).And.Contain("Подписи сторон").And.Contain("Деталь"));
        }
    }

    [Test]
    public void DeclinedOrderCanBeReturnedWithoutRepairAndStaffPermissionsApply()
    {
        SaveCompany();
        var order = NewOrder();
        _orders.SaveDiagnosis(order.Id, "Диагноз", "План");
        _orders.Decline(order.Id);
        _orders.Issue(order.Id);
        _access.CurrentRole = UserRole.Receptionist;
        Assert.Throws<InvalidOperationException>(() => SaveCompany());
        Assert.Throws<InvalidOperationException>(() => _documents.Preview(order.Id, OrderDocumentKind.Agreement, new()));
        var returned = _documents.Archive(order.Id, OrderDocumentKind.Completion, new());
        Assert.That(Lines(returned), Has.Some.Contains("Ремонт не выполнялся"));
        Assert.That(Lines(returned), Has.Some.Contains($"Итого: {0m:N2} ₽"));
        _access.CurrentRole = UserRole.Technician;
        Assert.Throws<InvalidOperationException>(() => _documents.Find(order.Id, OrderDocumentKind.Completion));
    }

    private RepairOrder NewOrder() => _orders.Create("Анна", "123", "Ноутбук", "N", "A-100", "Не загружается", "Кабель");
    private void SaveCompany() => _documents.SaveCompany("Учебный сервис", "Учебный адрес", "1234567890", "", "");
    private static IEnumerable<string> Lines(OrderDocument document) => document.Sections.SelectMany(x => x.Lines);
}
