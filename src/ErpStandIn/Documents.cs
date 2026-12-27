using System.Text.Json.Serialization;

namespace ErpStandIn;

// The stand-in's own records. Property names on the wire are in ODataViews.cs.

public sealed class SalesOrder
{
    public required string Number { get; init; }
    public required string SoldTo { get; set; }
    public required string PurchaseOrder { get; init; }
    public required DateOnly OrderedOn { get; init; }
    public required DateOnly RequestedOn { get; init; }
    public required string Currency { get; init; }
    public required DateTimeOffset ChangedAt { get; set; }
    public required List<SalesOrderItem> Items { get; init; }

    [JsonIgnore]
    public decimal NetTotal => Items.Where(i => i.RejectionReason == "").Sum(i => i.NetAmount);
}

public sealed class SalesOrderItem
{
    public required string Number { get; init; }
    public required string Material { get; init; }
    public required string Text { get; init; }
    public required decimal Quantity { get; set; }
    public required string Unit { get; init; }
    public required decimal NetAmount { get; set; }
    public string RejectionReason { get; set; } = "";
    public required List<ScheduleLine> Schedule { get; init; }
}

public sealed class ScheduleLine
{
    public required string Number { get; init; }
    public required DateOnly RequestedOn { get; init; }
    public DateOnly? ConfirmedOn { get; set; }
    public required decimal Quantity { get; set; }
    public required decimal ConfirmedQuantity { get; set; }
}

public sealed class Delivery
{
    public required string Number { get; init; }
    public required string SoldTo { get; set; }
    public required DateOnly PlannedGoodsIssueOn { get; init; }
    public required DateOnly DeliverOn { get; init; }
    public DateOnly? GoodsIssuedOn { get; set; }
    public DateOnly? ReceivedOn { get; set; }

    /// <summary>A date without a time, as in the published service: LastChangeDate is all a delivery has.</summary>
    public required DateOnly ChangedOn { get; set; }

    public required List<DeliveryItem> Items { get; init; }
}

public sealed class DeliveryItem
{
    public required string Number { get; init; }
    public required string OrderNumber { get; init; }
    public required string OrderItemNumber { get; init; }
    public required string Material { get; init; }
    public required decimal Quantity { get; set; }
    public required string Unit { get; init; }
}
