using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using RepairDesk.Services;

namespace RepairDesk.Views;

public static class OrderDocumentLayout
{
    public static FlowDocument Create(OrderDocument source, string recipient)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(48),
            ColumnWidth = double.PositiveInfinity,
            FontFamily = new FontFamily("Times New Roman"),
            FontSize = 15
        };
        doc.Blocks.Add(new Paragraph(new Run(source.Title))
        {
            FontWeight = FontWeights.Bold,
            FontSize = 25,
            Margin = new Thickness(0, 0, 0, 8)
        });
        Add($"№ {source.Number} от {source.PreparedAt:dd.MM.yyyy HH:mm}");
        Add(recipient);
        foreach (var section in source.Sections)
        {
            doc.Blocks.Add(new Paragraph(new Run(section.Title))
            {
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 13, 0, 4),
                KeepWithNext = true
            });
            foreach (var line in section.Lines) Add(line);
            if (section.Columns is { } columns && section.Rows is { } rows)
                AddTable(doc, columns, rows);
        }
        doc.Blocks.Add(new Paragraph(new Run("Подписи сторон"))
        {
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 18, 0, 4),
            KeepWithNext = true
        });
        Add($"Исполнитель: {source.Employee}  __________________");
        Add($"Заказчик: {source.Customer}  __________________");
        Add("Дата подписания: __________________");
        return doc;

        void Add(string line) => doc.Blocks.Add(new Paragraph(new Run(line)) { Margin = new Thickness(0, 0, 0, 4) });
    }

    private static void AddTable(FlowDocument doc, string[] columns, string[][] rows)
    {
        var table = new Table { CellSpacing = 0 };
        for (var i = 0; i < columns.Length; i++)
            table.Columns.Add(new TableColumn { Width = new GridLength(i == 0 ? 2 : 1, GridUnitType.Star) });
        var group = new TableRowGroup();
        table.RowGroups.Add(group);
        AddRow(columns, true);
        foreach (var row in rows) AddRow(row, false);
        doc.Blocks.Add(table);

        void AddRow(string[] values, bool header)
        {
            var row = new TableRow();
            group.Rows.Add(row);
            foreach (var value in values)
            {
                var paragraph = new Paragraph(new Run(value)) { Margin = new Thickness(0), KeepTogether = true };
                row.Cells.Add(new TableCell(paragraph)
                {
                    Padding = new Thickness(5),
                    BorderThickness = new Thickness(0, 0, 0, 0.75),
                    BorderBrush = Brushes.LightGray,
                    FontWeight = header ? FontWeights.Bold : FontWeights.Normal
                });
            }
        }
    }
}
