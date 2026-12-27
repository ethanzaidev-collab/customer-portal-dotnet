using System.Globalization;
using System.Text.Json;
using CustomerPortal.Data;
using CustomerPortal.Orders;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Erp;

public enum Applied { New, Changed, Same, Older }

/// <summary>
/// Puts one ERP document into the portal's copy. Every document is a full snapshot, so the only questions are whether it is
/// newer than what is there, and what it changes. That makes repeats and wrong order harmless.
/// </summary>
/// <param name="firstImport">Nothing is announced as a change while the copy is being filled for the first time.</param>
public sealed class ErpCopy(PortalDb db, DateTimeOffset now, bool firstImport)
{
    /// <summary>
    /// A later change date wins. With the same one, the later request wins: its number was drawn before it was sent, so a
    /// slow answer to an early question cannot overwrite a quick answer to a late one.
    /// </summary>
    public static bool IsNewer<T>(T changed, long readNo, T storedChanged, long storedReadNo) where T : IComparable<T>
    {
        int byDate = changed.CompareTo(storedChanged);
        return byDate > 0 || (byDate == 0 && readNo > storedReadNo);
    }

    public async Task<Applied> OrderAsync(ErpOrder document, long readNo, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await LockAsync($"order:{document.OrderNo}", cancel);
        var stored = await db.Orders.Include(o => o.Items).ThenInclude(i => i.Schedule).AsSplitQuery().AsNoTracking()
            .FirstOrDefaultAsync(o => o.OrderNo == document.OrderNo, cancel);
        if (stored is not null && !IsNewer(document.ChangedAt, readNo, stored.ChangedAt, stored.ReadNo))
        {
            return Applied.Older;
        }

        var next = new Order
        {
            OrderNo = document.OrderNo,
            CompanyNo = document.SoldTo,
            PurchaseOrder = document.PurchaseOrder,
            OrderedOn = document.OrderedOn,
            RequestedOn = document.RequestedOn,
            Currency = document.Currency,
            NetTotal = document.NetTotal,
            ChangedAt = document.ChangedAt,
            ReadNo = readNo,
            Items = document.Items.Select(i => new OrderItem
            {
                OrderNo = document.OrderNo,
                ItemNo = i.ItemNo,
                Material = i.Material,
                Description = i.Description,
                Quantity = i.Quantity,
                Unit = i.Unit,
                NetAmount = i.NetAmount,
                Cancelled = i.Cancelled,
                ErpDeliveryStatus = i.DeliveryStatus,
                Schedule = i.Schedule.Select(l => new ScheduleLine
                {
                    OrderNo = document.OrderNo,
                    ItemNo = i.ItemNo,
                    LineNo = l.LineNo,
                    RequestedOn = l.RequestedOn,
                    ConfirmedOn = l.ConfirmedOn,
                    ConfirmedQuantity = l.ConfirmedQuantity,
                }).ToList(),
            }).ToList(),
        };
        next.Stage = DeliveryProgress.OfOrder(next, await DeliveriesOfAsync(next.OrderNo, next.CompanyNo, cancel));

        if (stored is not null && Content(stored) == Content(next))
        {
            await db.Orders.Where(o => o.OrderNo == next.OrderNo).ExecuteUpdateAsync(o => o
                .SetProperty(x => x.ChangedAt, next.ChangedAt).SetProperty(x => x.ReadNo, readNo), cancel);
            await transaction.CommitAsync(cancel);
            return Applied.Same;
        }

        if (stored is not null && stored.CompanyNo != next.CompanyNo)
        {
            // The order now belongs to somebody else, who must not read what happened before.
            await db.OrderChanges.Where(c => c.OrderNo == next.OrderNo).ExecuteDeleteAsync(cancel);
        }
        else if (stored is not null)
        {
            db.OrderChanges.AddRange(Compare(stored, next));
        }

        await db.Orders.Where(o => o.OrderNo == next.OrderNo).ExecuteDeleteAsync(cancel);
        db.Orders.Add(next);
        await SaveAsync(cancel);
        await transaction.CommitAsync(cancel);
        return stored is null ? Applied.New : Applied.Changed;
    }

    public async Task<Applied> DeliveryAsync(ErpDelivery document, long readNo, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await LockAsync($"delivery:{document.DeliveryNo}", cancel);
        var stored = await db.Deliveries.Include(d => d.Items).AsNoTracking().FirstOrDefaultAsync(d => d.DeliveryNo == document.DeliveryNo, cancel);
        if (stored is not null && !IsNewer(document.ChangedOn, readNo, stored.ChangedOn, stored.ReadNo))
        {
            return Applied.Older;
        }

        var next = new Delivery
        {
            DeliveryNo = document.DeliveryNo,
            CompanyNo = document.SoldTo,
            PlannedGoodsIssueOn = document.PlannedGoodsIssueOn,
            DeliverOn = document.DeliverOn,
            GoodsIssuedOn = document.GoodsIssuedOn,
            ReceivedOn = document.ReceivedOn,
            ChangedOn = document.ChangedOn,
            ReadNo = readNo,
            Items = document.Items.Select(i => new DeliveryItem
            {
                DeliveryNo = document.DeliveryNo,
                ItemNo = i.ItemNo,
                OrderNo = i.OrderNo,
                OrderItemNo = i.OrderItemNo,
                Quantity = i.Quantity,
                Unit = i.Unit,
            }).ToList(),
        };
        if (stored is not null && Content(stored) == Content(next))
        {
            await db.Deliveries.Where(d => d.DeliveryNo == next.DeliveryNo).ExecuteUpdateAsync(d => d
                .SetProperty(x => x.ChangedOn, next.ChangedOn).SetProperty(x => x.ReadNo, readNo), cancel);
            await transaction.CommitAsync(cancel);
            return Applied.Same;
        }

        var orders = OrdersOf(stored).Union(OrdersOf(next)).Order(StringComparer.Ordinal).ToList();
        await LockOrdersAsync(orders, cancel);
        foreach (string order in OrdersOf(next))
        {
            db.OrderChanges.AddRange(Compare(stored, next, order));
        }

        await db.Deliveries.Where(d => d.DeliveryNo == next.DeliveryNo).ExecuteDeleteAsync(cancel);
        db.Deliveries.Add(next);
        await SaveAsync(cancel);
        await UpdateStagesAsync(orders, cancel);
        await transaction.CommitAsync(cancel);
        return stored is null ? Applied.New : Applied.Changed;
    }

    public async Task RemoveOrderAsync(string number, long readBefore, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await LockAsync($"order:{number}", cancel);
        if (await db.Orders.Where(o => o.OrderNo == number && o.ReadNo < readBefore).ExecuteDeleteAsync(cancel) > 0)
        {
            await db.OrderChanges.Where(c => c.OrderNo == number).ExecuteDeleteAsync(cancel);
        }

        await transaction.CommitAsync(cancel);
    }

    public async Task RemoveDeliveryAsync(string number, long readBefore, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await LockAsync($"delivery:{number}", cancel);
        var stored = await db.Deliveries.Include(d => d.Items).AsNoTracking()
            .FirstOrDefaultAsync(d => d.DeliveryNo == number && d.ReadNo < readBefore, cancel);
        if (stored is null)
        {
            return;
        }

        var orders = OrdersOf(stored);
        await LockOrdersAsync(orders, cancel);
        await db.Deliveries.Where(d => d.DeliveryNo == number).ExecuteDeleteAsync(cancel);
        db.OrderChanges.AddRange(orders.Select(o => Change(o, stored.CompanyNo, ChangeKind.DeliveryWithdrawn, number)));
        await SaveAsync(cancel);
        await UpdateStagesAsync(orders, cancel);
        await transaction.CommitAsync(cancel);
    }

    // ---- what changed ----

    private IEnumerable<OrderChange> Compare(Order before, Order after)
    {
        if (firstImport)
        {
            yield break;
        }

        foreach (var item in after.Items)
        {
            var old = before.Items.FirstOrDefault(i => i.ItemNo == item.ItemNo);
            if (old is null)
            {
                yield return Change(ChangeKind.ItemAdded, item.ItemNo, null, item.Description);
                continue;
            }

            if (item.Cancelled && !old.Cancelled)
            {
                yield return Change(ChangeKind.ItemCancelled, item.ItemNo, null, item.Description);
                continue;
            }

            if (item.Quantity != old.Quantity)
            {
                yield return Change(ChangeKind.QuantityChanged, item.ItemNo, $"{Exact(old.Quantity)} {old.Unit}", $"{Exact(item.Quantity)} {item.Unit}");
            }

            if (Expected(item) != Expected(old))
            {
                yield return Change(ChangeKind.ConfirmedDateMoved, item.ItemNo, Iso(Expected(old)), Iso(Expected(item)));
            }
        }

        foreach (var gone in before.Items.Where(i => after.Items.All(a => a.ItemNo != i.ItemNo)))
        {
            yield return Change(ChangeKind.ItemRemoved, gone.ItemNo, gone.Description, null);
        }

        OrderChange Change(ChangeKind kind, string subject, string? from, string? to) => this.Change(after.OrderNo, after.CompanyNo, kind, subject, from, to);
        static DateOnly? Expected(OrderItem item) => item.Schedule.Where(l => l.ConfirmedQuantity > 0).Max(l => l.ConfirmedOn);
    }

    private IEnumerable<OrderChange> Compare(Delivery? before, Delivery after, string order)
    {
        if (firstImport)
        {
            yield break;
        }

        if (after.GoodsIssuedOn is not null && before?.GoodsIssuedOn is null)
        {
            yield return Change(order, after.CompanyNo, ChangeKind.DeliveryShipped, after.DeliveryNo, null, Iso(after.GoodsIssuedOn));
        }
        else if (before is null)
        {
            yield return Change(order, after.CompanyNo, ChangeKind.DeliveryPlanned, after.DeliveryNo, null, Iso(after.PlannedGoodsIssueOn));
        }

        if (after.ReceivedOn is not null && before?.ReceivedOn is null)
        {
            yield return Change(order, after.CompanyNo, ChangeKind.DeliveryReceived, after.DeliveryNo, null, Iso(after.ReceivedOn));
        }
    }

    private OrderChange Change(string order, string company, ChangeKind kind, string subject, string? from = null, string? to = null) =>
        new() { OrderNo = order, CompanyNo = company, NoticedAt = now, Kind = kind, Subject = subject, OldValue = from, NewValue = to };

    // ---- helpers ----

    private static List<string> OrdersOf(Delivery? delivery) =>
        delivery is null ? [] : delivery.Items.Select(i => i.OrderNo).Where(o => o != "").Distinct().Order(StringComparer.Ordinal).ToList();

    private async Task LockOrdersAsync(IEnumerable<string> sorted, CancellationToken cancel)
    {
        foreach (string order in sorted)
        {
            await LockAsync($"order:{order}", cancel);
        }
    }

    private Task LockAsync(string what, CancellationToken cancel) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({what}, 0))", cancel);

    private Task<List<DeliveryItem>> DeliveriesOfAsync(string order, string company, CancellationToken cancel) => db.DeliveryItems
        .Include(i => i.Delivery).AsNoTracking().Where(i => i.OrderNo == order && i.Delivery.CompanyNo == company).ToListAsync(cancel);

    private async Task UpdateStagesAsync(IEnumerable<string> orders, CancellationToken cancel)
    {
        foreach (string number in orders)
        {
            var order = await db.Orders.Include(o => o.Items).ThenInclude(i => i.Schedule).AsSplitQuery().AsNoTracking()
                .FirstOrDefaultAsync(o => o.OrderNo == number, cancel);
            if (order is null)
            {
                continue; // The delivery came first. The order will count it when it arrives.
            }

            var stage = DeliveryProgress.OfOrder(order, await DeliveriesOfAsync(number, order.CompanyNo, cancel));
            await db.Orders.Where(o => o.OrderNo == number).ExecuteUpdateAsync(o => o.SetProperty(x => x.Stage, stage), cancel);
        }
    }

    private async Task SaveAsync(CancellationToken cancel)
    {
        await db.SaveChangesAsync(cancel);
        db.ChangeTracker.Clear();
    }

    private static string Exact(decimal number) => number.ToString("0.###", CultureInfo.InvariantCulture);

    private static string? Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Everything a customer could see, in a form that can be compared.</summary>
    private static string Content(Order o) => JsonSerializer.Serialize(new object?[]
    {
        o.CompanyNo, o.PurchaseOrder, o.OrderedOn, o.RequestedOn, o.Currency, Exact(o.NetTotal), o.Stage,
        o.Items.OrderBy(i => i.ItemNo, StringComparer.Ordinal).Select(i => new object?[]
        {
            i.ItemNo, i.Material, i.Description, Exact(i.Quantity), i.Unit, Exact(i.NetAmount), i.Cancelled, i.ErpDeliveryStatus,
            i.Schedule.OrderBy(l => l.LineNo, StringComparer.Ordinal).Select(l => new object?[] { l.LineNo, l.RequestedOn, l.ConfirmedOn, Exact(l.ConfirmedQuantity) }),
        }),
    });

    private static string Content(Delivery d) => JsonSerializer.Serialize(new object?[]
    {
        d.CompanyNo, d.PlannedGoodsIssueOn, d.DeliverOn, d.GoodsIssuedOn, d.ReceivedOn,
        d.Items.OrderBy(i => i.ItemNo, StringComparer.Ordinal).Select(i => new object?[] { i.ItemNo, i.OrderNo, i.OrderItemNo, Exact(i.Quantity), i.Unit }),
    });
}
