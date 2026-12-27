using System.Text.Json;

namespace ErpStandIn;

public sealed class NoSuchDocumentException(string message) : Exception(message);

/// <summary>The ERP's documents, and the few things that can happen to them. Kept in a file when a path is given.</summary>
public sealed class ErpStore
{
    private sealed record Snapshot(List<SalesOrder> Orders, List<Delivery> Deliveries);

    private readonly Lock _lock = new();
    private readonly string? _path;
    private readonly TimeProvider _clock;
    private List<SalesOrder> _orders;
    private List<Delivery> _deliveries;

    public ErpStore(TimeProvider? clock = null, string? path = null)
    {
        _clock = clock ?? TimeProvider.System;
        _path = path;
        if (path is not null && File.Exists(path))
        {
            var saved = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path))
                ?? throw new InvalidDataException($"{path} is empty");
            (_orders, _deliveries) = (saved.Orders, saved.Deliveries);
        }
        else
        {
            (_orders, _deliveries) = SampleData.Create(Today);
            Save();
        }
    }

    private DateOnly Today => DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime);

    public T Read<T>(Func<IReadOnlyList<SalesOrder>, IReadOnlyList<Delivery>, T> read)
    {
        lock (_lock)
        {
            return read(_orders, _deliveries);
        }
    }

    /// <summary>For tests: any change, without touching the change dates.</summary>
    public void Edit(Action<List<SalesOrder>, List<Delivery>> edit)
    {
        lock (_lock)
        {
            edit(_orders, _deliveries);
            Save();
        }
    }

    public void MoveConfirmedDate(string orderNumber, int days) => ChangeOrder(orderNumber, order =>
    {
        foreach (var line in order.Items.Where(i => i.RejectionReason == "").SelectMany(i => i.Schedule).Where(l => l.ConfirmedOn is not null))
        {
            line.ConfirmedOn = line.ConfirmedOn!.Value.AddDays(days);
        }
    });

    public void CancelItem(string orderNumber, string itemNumber) => ChangeOrder(orderNumber, order =>
    {
        var item = order.Items.FirstOrDefault(i => i.Number == itemNumber)
            ?? throw new NoSuchDocumentException($"Order {orderNumber} has no item {itemNumber}");
        item.RejectionReason = "Z1";
    });

    /// <summary>
    /// Ships everything of an order that has not left yet, using an open delivery if there is one. The change date of the
    /// order stays as it was: the portal must not count on a shipment changing it.
    /// </summary>
    public string Ship(string orderNumber)
    {
        string number = "";
        ChangeOrder(orderNumber, touch: false, change: order =>
        {
            var open = _deliveries.Where(d => d.GoodsIssuedOn is null && d.Items.Any(i => i.OrderNumber == orderNumber)).ToList();
            foreach (var delivery in open)
            {
                delivery.GoodsIssuedOn = Today;
                delivery.ChangedOn = Today;
                number = delivery.Number;
            }

            var rest = order.Items
                .Where(i => i.RejectionReason == "")
                .Select(i => (Item: i, Open: i.Quantity - InDeliveries(orderNumber, i.Number)))
                .Where(x => x.Open > 0)
                .ToList();
            if (rest.Count == 0)
            {
                return;
            }

            number = (_deliveries.Max(d => long.Parse(d.Number)) + 1).ToString();
            _deliveries.Add(new Delivery
            {
                Number = number,
                SoldTo = order.SoldTo,
                PlannedGoodsIssueOn = Today,
                DeliverOn = Today.AddDays(1),
                GoodsIssuedOn = Today,
                ChangedOn = Today,
                Items = rest.Select((x, i) => new DeliveryItem
                {
                    Number = ((i + 1) * 10).ToString(),
                    OrderNumber = orderNumber,
                    OrderItemNumber = x.Item.Number,
                    Material = x.Item.Material,
                    Quantity = x.Open,
                    Unit = x.Item.Unit,
                }).ToList(),
            });
        });
        return number;
    }

    /// <summary>A = nothing has left, B = part of it, C = all of it. Blank when there is nothing to deliver.</summary>
    public string DeliveryStatus(SalesOrder order, SalesOrderItem item)
    {
        if (item.RejectionReason != "")
        {
            return "";
        }

        decimal inDeliveries = InDeliveries(order.Number, item.Number);
        return inDeliveries >= item.Quantity ? "C" : inDeliveries > 0 ? "B" : "A";
    }

    public string DeliveryStatus(SalesOrder order)
    {
        var all = order.Items.Select(i => DeliveryStatus(order, i)).Where(s => s != "").ToList();
        return all.Count == 0 ? "" : all.All(s => s == "C") ? "C" : all.All(s => s == "A") ? "A" : "B";
    }

    private decimal InDeliveries(string orderNumber, string itemNumber) => _deliveries
        .Where(d => d.GoodsIssuedOn is not null)
        .SelectMany(d => d.Items)
        .Where(i => i.OrderNumber == orderNumber && i.OrderItemNumber == itemNumber)
        .Sum(i => i.Quantity);

    private void ChangeOrder(string number, Action<SalesOrder> change, bool touch = true)
    {
        lock (_lock)
        {
            var order = _orders.FirstOrDefault(o => o.Number == number)
                ?? throw new NoSuchDocumentException($"There is no order {number}");
            change(order);
            if (touch)
            {
                order.ChangedAt = _clock.GetUtcNow();
            }

            Save();
        }
    }

    private void Save()
    {
        if (_path is null)
        {
            return;
        }

        string next = _path + ".next";
        File.WriteAllText(next, JsonSerializer.Serialize(new Snapshot(_orders, _deliveries)));
        File.Move(next, _path, overwrite: true);
    }
}
