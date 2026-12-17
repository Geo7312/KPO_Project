using Microsoft.EntityFrameworkCore;
using RepairDesk.Data;
using RepairDesk.Domain;

namespace RepairDesk.Services;

public sealed record SummaryResult(int Total, int InRepair, int Ready, int Declined, int Issued, decimal Revenue)
{
    public override string ToString() =>
        $"Всего принятых заказов: {Total}\nВ работе: {InRepair}\nГотовы к выдаче: {Ready}\n" +
        $"Отказ без выдачи: {Declined}\nВыданы среди принятых: {Issued}\nСтоимость заказов, выданных за период: {Revenue:N2} ₽";
}

public sealed class SummaryService
{
    public SummaryResult GetSummary(DateTime? from = null, DateTime? through = null)
    {
        if (from?.Date > through?.Date) throw new ArgumentException("Начало периода должно предшествовать концу.");
        using var db = new RepairDbContext();
        var orders = db.Orders.AsNoTracking().Include(x => x.Works).Include(x => x.Parts).AsSplitQuery().ToList();
        var accepted = orders.Where(x => InPeriod(x.CreatedAt)).ToList();
        var revenue = orders.Where(x => x.IssuedAt is DateTime date && InPeriod(date)).Sum(x => x.Total);
        return new SummaryResult(accepted.Count, accepted.Count(x => x.Status == OrderStatus.InRepair),
            accepted.Count(x => x.Status == OrderStatus.Ready), accepted.Count(x => x.Status == OrderStatus.Declined),
            accepted.Count(x => x.Status == OrderStatus.Issued), revenue);

        bool InPeriod(DateTime date) => (!from.HasValue || date.Date >= from.Value.Date)
            && (!through.HasValue || date.Date <= through.Value.Date);
    }
}
