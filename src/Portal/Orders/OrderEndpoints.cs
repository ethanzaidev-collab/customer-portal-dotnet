using CustomerPortal.Data;
using CustomerPortal.Erp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CustomerPortal.Orders;

/// <param name="AsOf">When the ERP was last read completely. Null: never.</param>
/// <param name="Current">False once that is too long ago. The page then says so.</param>
public sealed record Freshness(DateTimeOffset? AsOf, bool Current);

public sealed record OrderRow(string OrderNo, string PurchaseOrder, DateOnly? OrderedOn, DateOnly? RequestedOn, DateOnly? ExpectedOn,
    DateOnly? ShippedOn, Stage Stage, bool Late, string Currency, decimal NetTotal, int Items, int OpenRequests);

public sealed record OrderList(Freshness Freshness, IReadOnlyList<OrderRow> Orders, int Total, int Page, int PageSize);

public sealed record ItemView(string ItemNo, string Material, string Description, decimal Quantity, string Unit, decimal NetAmount, Stage Stage,
    bool Late, decimal? Shipped, decimal Confirmed, DateOnly? RequestedOn, DateOnly? ExpectedOn, DateOnly? ShippedOn);

public sealed record DeliveryView(string DeliveryNo, DateOnly? PlannedGoodsIssueOn, DateOnly? DeliverOn, DateOnly? GoodsIssuedOn,
    DateOnly? ReceivedOn, IReadOnlyList<DeliveryItemView> Items);

public sealed record DeliveryItemView(string OrderItemNo, decimal Quantity, string Unit);

public sealed record ChangeView(DateTimeOffset NoticedAt, ChangeKind Kind, string Subject, string? OldValue, string? NewValue);

public sealed record RequestLink(int Number, string Subject, RequestStatus Status);

/// <param name="UpdateUnreadable">The ERP has a newer version of this order that the portal could not read.</param>
public sealed record OrderView(Freshness Freshness, bool UpdateUnreadable, OrderRow Order, string? Company, IReadOnlyList<ItemView> Items,
    IReadOnlyList<DeliveryView> Deliveries, IReadOnlyList<ChangeView> Changes, IReadOnlyList<RequestLink> Requests);

public enum OrderFilter { Open, Shipped, All }

public static class OrderEndpoints
{
    private const int PageSize = 25;
    private static readonly Stage[] Finished = [Stage.Shipped, Stage.Delivered, Stage.Cancelled];

    public static void MapOrders(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/orders", ListAsync).RequireAuthorization(Auth.Policies.Customer);

        // Support opens orders from a request. The database decides which orders the caller has.
        routes.MapGet("/api/orders/{orderNo}", GetAsync);
    }

    private static async Task<IResult> ListAsync(PortalDb db, TimeProvider clock, IOptions<ErpOptions> erp, CancellationToken cancel,
        string? search = null, string? show = null, int page = 1)
    {
        if (!Query.TryRead(show, OrderFilter.Open, out var filter))
        {
            return Problem.Invalid("show", "Orders can be shown as open, shipped or all");
        }

        var orders = db.Orders.AsNoTracking();
        orders = filter switch
        {
            OrderFilter.Open => orders.Where(o => !Finished.Contains(o.Stage)),
            OrderFilter.Shipped => orders.Where(o => o.Stage == Stage.Shipped || o.Stage == Stage.Delivered),
            _ => orders,
        };
        string text = (search ?? "").Trim().ToLowerInvariant().Replace("\0", "");
        if (text != "")
        {
            orders = orders.Where(o => o.OrderNo.Contains(text) || o.PurchaseOrder.ToLower().Contains(text));
        }

        int total = await orders.CountAsync(cancel);
        page = Math.Clamp(page, 1, Math.Max(1, (total + PageSize - 1) / PageSize));
        orders = filter == OrderFilter.Open
            ? orders.OrderBy(o => o.RequestedOn).ThenBy(o => o.OrderNo)
            : orders.OrderByDescending(o => o.RequestedOn).ThenBy(o => o.OrderNo);
        var found = await orders.Skip((page - 1) * PageSize).Take(PageSize)
            .Include(o => o.Items).ThenInclude(i => i.Schedule).AsSplitQuery().ToListAsync(cancel);

        var numbers = found.Select(o => o.OrderNo).ToList();
        var deliveries = (await db.DeliveryItems.Include(i => i.Delivery).AsNoTracking()
            .Where(i => numbers.Contains(i.OrderNo)).ToListAsync(cancel)).ToLookup(i => i.OrderNo);
        var requests = await db.Requests.Where(r => r.OrderNo != null && numbers.Contains(r.OrderNo) && r.Status != RequestStatus.Resolved)
            .GroupBy(r => r.OrderNo!).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancel);

        var today = Today(clock);
        return Results.Json(new OrderList(await FreshnessAsync(db, clock, erp.Value, cancel),
            found.Select(o => Row(o, Progress(o, deliveries[o.OrderNo], today), requests.GetValueOrDefault(o.OrderNo))).ToList(),
            total, page, PageSize));
    }

    private static async Task<IResult> GetAsync(string orderNo, Caller caller, PortalDb db, TimeProvider clock, IOptions<ErpOptions> erp, CancellationToken cancel)
    {
        // The same answer for an order that does not exist and for somebody else's: neither tells more than "not yours".
        var order = orderNo.Contains('\0') ? null : await db.Orders.Include(o => o.Items).ThenInclude(i => i.Schedule).AsSplitQuery().AsNoTracking()
            .FirstOrDefaultAsync(o => o.OrderNo == orderNo, cancel);
        if (order is null)
        {
            return Problem.NotFound("There is no such order in your account");
        }

        var deliveries = await db.Deliveries.Include(d => d.Items).AsNoTracking()
            .Where(d => d.CompanyNo == order.CompanyNo && d.Items.Any(i => i.OrderNo == orderNo)).ToListAsync(cancel);
        var lines = deliveries.SelectMany(d => d.Items).Where(i => i.OrderNo == orderNo).ToList();
        var progress = Progress(order, lines, Today(clock));
        var changes = await db.OrderChanges.AsNoTracking().Where(c => c.OrderNo == orderNo && c.CompanyNo == order.CompanyNo)
            .OrderByDescending(c => c.NoticedAt).ThenBy(c => c.Id).Take(50)
            .Select(c => new ChangeView(c.NoticedAt, c.Kind, c.Subject, c.OldValue, c.NewValue)).ToListAsync(cancel);
        var requests = await db.Requests.AsNoTracking().Where(r => r.OrderNo == orderNo && r.CompanyNo == order.CompanyNo)
            .OrderByDescending(r => r.Number).Select(r => new RequestLink(r.Number, r.Subject, r.Status)).ToListAsync(cancel);
        bool unreadable = await db.SyncProblems.AnyAsync(p => p.Kind == DocumentKind.Order && p.DocumentNo == orderNo, cancel);
        string? company = caller.Access == Access.Support
            ? await db.Companies.Where(c => c.CompanyNo == order.CompanyNo).Select(c => c.Name).FirstOrDefaultAsync(cancel) ?? order.CompanyNo
            : null;

        return Results.Json(new OrderView(await FreshnessAsync(db, clock, erp.Value, cancel), unreadable,
            Row(order, progress, requests.Count(r => r.Status != RequestStatus.Resolved)), company,
            progress.Select(p => new ItemView(p.Item.ItemNo, p.Item.Material, p.Item.Description, p.Item.Quantity, p.Item.Unit, p.Item.NetAmount,
                p.State.Stage, p.State.Late, p.State.Shipped, p.State.Confirmed, p.State.RequestedOn, p.State.ExpectedOn, p.State.ShippedOn)).ToList(),
            deliveries.OrderBy(d => d.GoodsIssuedOn ?? DateOnly.MaxValue).ThenBy(d => d.DeliveryNo, StringComparer.Ordinal)
                .Select(d => new DeliveryView(d.DeliveryNo, d.PlannedGoodsIssueOn, d.DeliverOn, d.GoodsIssuedOn, d.ReceivedOn,
                    d.Items.Where(i => i.OrderNo == orderNo).OrderBy(i => i.ItemNo.Length).ThenBy(i => i.ItemNo, StringComparer.Ordinal)
                        .Select(i => new DeliveryItemView(i.OrderItemNo.TrimStart('0'), i.Quantity, i.Unit)).ToList())).ToList(),
            changes, requests));
    }

    private sealed record Line(OrderItem Item, ItemProgress State);

    private static List<Line> Progress(Order order, IEnumerable<DeliveryItem> deliveries, DateOnly today)
    {
        var all = deliveries.ToList();
        return order.Items.OrderBy(i => i.ItemNo.Length).ThenBy(i => i.ItemNo, StringComparer.Ordinal)
            .Select(i => new Line(i, DeliveryProgress.OfItem(i, order.RequestedOn, DeliveryProgress.For(i, all), today))).ToList();
    }

    private static OrderRow Row(Order order, IReadOnlyCollection<Line> lines, int openRequests)
    {
        var alive = lines.Where(l => l.State.Stage != Stage.Cancelled).ToList();
        return new OrderRow(order.OrderNo, order.PurchaseOrder, order.OrderedOn, order.RequestedOn, alive.Max(l => l.State.ExpectedOn),
            alive.Max(l => l.State.ShippedOn), order.Stage, alive.Any(l => l.State.Late), order.Currency, order.NetTotal, lines.Count, openRequests);
    }

    public static async Task<Freshness> FreshnessAsync(PortalDb db, TimeProvider clock, ErpOptions erp, CancellationToken cancel)
    {
        var asOf = await db.SyncStates.Select(s => s.DataAsOf).SingleAsync(cancel);
        return new Freshness(asOf, asOf is { } time && clock.GetUtcNow() - time <= TimeSpan.FromSeconds(erp.StaleAfterSeconds));
    }

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
}
