using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed class DocumentService
{
    public void Print(RepairOrder order, bool issue)
    {
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;

        var document = new FlowDocument { PagePadding = new Thickness(55), FontFamily = new FontFamily("Times New Roman"), FontSize = 14 };
        foreach (var line in Describe(order, issue)) document.Blocks.Add(new Paragraph(new Run(line)));
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, $"Заказ {order.Number}");
    }

    public static IReadOnlyList<string> Describe(RepairOrder order, bool issue)
    {
        if (issue && order.Status != OrderStatus.Issued) throw new InvalidOperationException("Сначала оформите выдачу.");
        var lines = new List<string> { issue ? "АКТ ВЫДАЧИ УСТРОЙСТВА" : "АКТ ПРИЁМА УСТРОЙСТВА" };
        Add($"Заказ {order.Number} от {order.CreatedAt:dd.MM.yyyy HH:mm}");
        Add($"Клиент: {order.CustomerName}; телефон: {order.Device.Customer.Phone}");
        Add($"Устройство: {order.DeviceName}; серийный номер: {order.Device.SerialNumber}");
        Add($"Неисправность со слов клиента: {order.Problem}");
        Add($"Комплектность: {order.Accessories}");
        if (!string.IsNullOrWhiteSpace(order.Diagnosis)) Add($"Диагностика: {order.Diagnosis}");
        if (!string.IsNullOrWhiteSpace(order.WorkPlan)) Add($"План работ: {order.WorkPlan}");
        if (issue)
        {
            Add(order.IssuedAt is DateTime date ? $"Выдано: {date:dd.MM.yyyy HH:mm}" : "Дата выдачи отсутствует в исходной записи");
            foreach (var work in order.Works) Add($"Работа: {work.Description} — {work.Price:N2} ₽");
            foreach (var part in order.Parts) Add($"Деталь: {part.PartName}, {part.Quantity} шт. — {part.Sum:N2} ₽");
            Add($"Итого: {order.Total:N2} ₽");
        }
        Add("Подпись сотрудника: ____________________    Подпись клиента: ____________________");
        return lines;
        void Add(string text) => lines.Add(text);
    }
}
