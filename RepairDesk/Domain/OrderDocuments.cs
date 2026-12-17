namespace RepairDesk.Domain;

public enum OrderDocumentKind { Intake, Agreement, Completion }

public sealed class CompanyDetails
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string TaxId { get; set; } = "";
    public string Registration { get; set; } = "";
    public string Phone { get; set; } = "";
}

public sealed class StoredOrderDocument
{
    public int Id { get; set; }
    public int RepairOrderId { get; set; }
    public OrderDocumentKind Kind { get; set; }
    public string Content { get; set; } = "";
    public bool IsDraft { get; set; }
}
