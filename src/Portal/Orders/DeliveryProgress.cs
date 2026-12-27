using CustomerPortal.Data;

namespace CustomerPortal.Orders;

/// <param name="Shipped">Null when it cannot be said, because a delivery counts in another unit than the order.</param>
/// <param name="ExpectedOn">The last confirmed date, or null if nothing is confirmed.</param>
public sealed record ItemProgress(Stage Stage, decimal? Shipped, decimal? InPreparation, decimal Confirmed, DateOnly? RequestedOn,
    DateOnly? ExpectedOn, DateOnly? ShippedOn, bool Late);

/// <summary>Works out how far an item and an order have come. Plain rules on plain data: no database, no clock.</summary>
public static class DeliveryProgress
{
    /// <param name="deliveries">Only the lines for this item, with their delivery loaded.</param>
    public static ItemProgress OfItem(OrderItem item, DateOnly? orderRequestedOn, IReadOnlyCollection<DeliveryItem> deliveries, DateOnly today)
    {
        var confirmedLines = item.Schedule.Where(l => l.ConfirmedOn is not null && l.ConfirmedQuantity > 0).ToList();
        decimal confirmed = confirmedLines.Sum(l => l.ConfirmedQuantity);
        var expected = confirmedLines.Max(l => l.ConfirmedOn);
        var requested = item.Schedule.Max(l => l.RequestedOn) ?? orderRequestedOn;

        var gone = deliveries.Where(d => d.Delivery.GoodsIssuedOn is not null).ToList();
        bool comparable = deliveries.All(d => d.Unit == item.Unit);
        decimal? shipped = comparable ? gone.Sum(d => d.Quantity) : null;
        decimal? preparing = comparable ? deliveries.Where(d => d.Delivery.GoodsIssuedOn is null).Sum(d => d.Quantity) : null;

        // Boxes cannot be subtracted from pieces. If the units differ, the ERP's own status has to do.
        bool all = comparable ? item.Quantity > 0 && shipped >= item.Quantity : item.ErpDeliveryStatus == "C";
        bool some = comparable ? shipped > 0 : item.ErpDeliveryStatus == "B" || gone.Count > 0;

        var stage =
            item.Cancelled ? Stage.Cancelled
            : all ? gone.Count > 0 && gone.All(d => d.Delivery.ReceivedOn is not null) ? Stage.Delivered : Stage.Shipped
            : some ? Stage.PartlyShipped
            : deliveries.Count > 0 ? Stage.InPreparation
            : confirmed > 0 && confirmed >= item.Quantity ? Stage.Confirmed
            : confirmed > 0 ? Stage.PartlyConfirmed
            : Stage.Unconfirmed;

        bool open = stage is not (Stage.Cancelled or Stage.Shipped or Stage.Delivered);
        bool late = open && ((expected is not null && expected > requested) || today > (expected ?? requested ?? DateOnly.MaxValue));
        return new ItemProgress(stage, shipped, preparing, confirmed, requested, expected, gone.Max(d => d.Delivery.GoodsIssuedOn), late);
    }

    /// <summary>An order is as far as all of its items are; one shipped item is enough for "partly shipped".</summary>
    public static Stage OfOrder(IReadOnlyCollection<Stage> items)
    {
        var alive = items.Where(s => s != Stage.Cancelled).ToList();
        return alive.Count == 0 ? items.Count == 0 ? Stage.Unconfirmed : Stage.Cancelled
            : alive.All(s => s == Stage.Delivered) ? Stage.Delivered
            : alive.All(s => s is Stage.Shipped or Stage.Delivered) ? Stage.Shipped
            : alive.Any(s => s is Stage.Shipped or Stage.Delivered or Stage.PartlyShipped) ? Stage.PartlyShipped
            : alive.Any(s => s == Stage.InPreparation) ? Stage.InPreparation
            : alive.All(s => s == Stage.Confirmed) ? Stage.Confirmed
            : alive.Any(s => s is Stage.Confirmed or Stage.PartlyConfirmed) ? Stage.PartlyConfirmed
            : Stage.Unconfirmed;
    }

    public static Stage OfOrder(Order order, IReadOnlyCollection<DeliveryItem> deliveries) =>
        // The day only decides about lateness, which is not asked for here.
        OfOrder(order.Items.Select(i => OfItem(i, order.RequestedOn, For(i, deliveries), DateOnly.MinValue).Stage).ToList());

    public static List<DeliveryItem> For(OrderItem item, IEnumerable<DeliveryItem> deliveries) =>
        deliveries.Where(d => d.OrderNo == item.OrderNo && SameItem(d.OrderItemNo, item.ItemNo)).ToList();

    /// <summary>The ERP writes item numbers with and without leading zeros: "000010" and "10".</summary>
    private static bool SameItem(string a, string b) => a.TrimStart('0') == b.TrimStart('0');
}
