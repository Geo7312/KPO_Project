using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Win32;
using RepairDesk.Domain;
using RepairDesk.Services;

namespace RepairDesk.Views;

public partial class OrderDocumentsWindow : Window
{
    private sealed record Choice(OrderDocumentKind Kind, string Title);

    private readonly RepairOrder _order;
    private readonly DocumentService _service;
    private readonly Dictionary<OrderDocumentKind, DocumentTerms> _drafts = [];
    private OrderDocument? _saved;

    public OrderDocumentsWindow(RepairOrder order, DocumentService service)
    {
        _order = order;
        _service = service;
        InitializeComponent();
        OrderHeading.Text = $"Документы заказа {order.Number}";
        Kind.ItemsSource = new Choice[]
        {
            new(OrderDocumentKind.Intake, "Договор приёма устройства"),
            new(OrderDocumentKind.Agreement, "Соглашение на ремонт"),
            new(OrderDocumentKind.Completion, "Акт выдачи и отчёт о работах")
        };
        Kind.SelectedIndex = 0;
        Recipient.SelectedIndex = 0;
        Kind.SelectionChanged += (_, change) =>
        {
            if (_saved is null && change.RemovedItems.Count > 0 && change.RemovedItems[0] is Choice previous)
                _drafts[previous.Kind] = GetTerms();
            SelectKind();
        };
        Recipient.SelectionChanged += (_, _) => ShowPreview();
        SelectKind();
    }

    private OrderDocumentKind SelectedKind => ((Choice)Kind.SelectedItem).Kind;
    private string SelectedRecipient => (string)((ComboBoxItem)Recipient.SelectedItem).Content;

    private void SelectKind()
    {
        _saved = null;
        SetTerms(new DocumentTerms());
        TryRun(() =>
        {
            _saved = _service.Find(_order.Id, SelectedKind);
            SetTerms(_saved?.Terms ?? _drafts.GetValueOrDefault(SelectedKind) ??
                _service.FindDraft(_order.Id, SelectedKind) ?? new DocumentTerms());
            IntakeFields.Visibility = SelectedKind == OrderDocumentKind.Intake ? Visibility.Visible : Visibility.Collapsed;
            DueFields.Visibility = SelectedKind == OrderDocumentKind.Completion ? Visibility.Collapsed : Visibility.Visible;
            DueLabel.Content = SelectedKind == OrderDocumentKind.Intake ? "Срок диагностики" : "Срок ремонта";
            PaymentLabel.Content = SelectedKind == OrderDocumentKind.Intake ? "Стоимость диагностики, оплата или аванс" : "Оплата или аванс";
            WarrantyFields.Visibility = SelectedKind == OrderDocumentKind.Intake ? Visibility.Collapsed : Visibility.Visible;
            TermsPanel.IsEnabled = _saved is null;
            ArchiveButton.IsEnabled = _saved is null;
            DraftButton.IsEnabled = _saved is null;
        });
        ShowPreview();
    }

    private DocumentTerms GetTerms() => new(Condition.Text, DeviceValue.Text, Due.Text, Payment.Text, Warranty.Text, Notes.Text);

    private void SetTerms(DocumentTerms terms)
    {
        Condition.Text = terms.DeviceCondition;
        DeviceValue.Text = terms.DeviceValue;
        Due.Text = terms.Due;
        Payment.Text = terms.Payment;
        Warranty.Text = terms.Warranty;
        Notes.Text = terms.Notes;
    }

    private OrderDocument Current() => _saved ?? _service.Preview(_order.Id, SelectedKind, GetTerms());

    private void ShowPreview()
    {
        Preview.Document = null;
        TryRun(() =>
        {
            Preview.Document = OrderDocumentLayout.Create(Current(), SelectedRecipient);
            Status.Text = _saved is not null
                ? "Сохранённый экземпляр из карточки заказа."
                : "Предпросмотр. Проверьте сведения и сохраните экземпляр в карточке заказа.";
        });
    }

    private void Preview_Click(object sender, RoutedEventArgs e) => ShowPreview();

    private void Draft_Click(object sender, RoutedEventArgs e) => TryRun(() =>
    {
        _service.SaveDraft(_order.Id, SelectedKind, GetTerms());
        ShowPreview();
        Status.Text = "Черновик сохранён. Его можно открыть после записи согласия в заказе.";
    });

    private void Archive_Click(object sender, RoutedEventArgs e) => TryRun(() =>
    {
        _service.Archive(_order.Id, SelectedKind, GetTerms());
        SelectKind();
    });

    private void Save_Click(object sender, RoutedEventArgs e) => TryRun(() =>
    {
        var source = Current();
        var suffix = Recipient.SelectedIndex == 0 ? "клиент" : "компания";
        var dialog = new SaveFileDialog { Filter = "Документ Word (*.rtf)|*.rtf", FileName = $"{source.Number}-{suffix}.rtf" };
        if (dialog.ShowDialog(this) != true) return;
        var doc = OrderDocumentLayout.Create(source, SelectedRecipient);
        using var stream = File.Create(dialog.FileName);
        new TextRange(doc.ContentStart, doc.ContentEnd).Save(stream, DataFormats.Rtf);
        Status.Text = "Экземпляр сохранён в файл.";
    });

    private void Print_Click(object sender, RoutedEventArgs e) => TryRun(() =>
    {
        var source = Current();
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        var doc = OrderDocumentLayout.Create(source, SelectedRecipient);
        var paginator = ((IDocumentPaginatorSource)doc).DocumentPaginator;
        paginator.PageSize = new Size(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight);
        dialog.PrintDocument(paginator, $"{source.Number} — {SelectedRecipient}");
        Status.Text = "Экземпляр отправлен на печать.";
    });

    private void TryRun(Action action)
    {
        try { action(); }
        catch (Exception error) { Status.Text = error.Message; }
    }
}
