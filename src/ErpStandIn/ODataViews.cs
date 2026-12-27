namespace ErpStandIn;

/// <summary>
/// Which properties the two services show. Names and types are those SAP publishes for API_SALES_ORDER_SRV and
/// API_OUTBOUND_DELIVERY_SRV;v=0002; see docs/odata-subset.md for the source of each.
/// </summary>
public static class ODataViews
{
    public static Entity Of(SalesOrder order, ErpStore store) => new(
        "API_SALES_ORDER_SRV.A_SalesOrderType", $"'{order.Number}'",
        new()
        {
            ["SalesOrder"] = order.Number,
            ["SalesOrderType"] = "OR",
            ["SoldToParty"] = order.SoldTo,
            ["PurchaseOrderByCustomer"] = order.PurchaseOrder,
            ["SalesOrderDate"] = order.OrderedOn,
            ["RequestedDeliveryDate"] = order.RequestedOn,
            ["TotalNetAmount"] = order.NetTotal,
            ["TransactionCurrency"] = order.Currency,
            ["OverallDeliveryStatus"] = store.DeliveryStatus(order),
            ["LastChangeDateTime"] = order.ChangedAt,
        },
        new()
        {
            ["to_Item"] = order.Items.Select(item => new Entity(
                "API_SALES_ORDER_SRV.A_SalesOrderItemType", $"SalesOrder='{order.Number}',SalesOrderItem='{item.Number}'",
                new()
                {
                    ["SalesOrder"] = order.Number,
                    ["SalesOrderItem"] = item.Number,
                    ["Material"] = item.Material,
                    ["SalesOrderItemText"] = item.Text,
                    ["RequestedQuantity"] = item.Quantity,
                    ["RequestedQuantityUnit"] = item.Unit,
                    ["NetAmount"] = item.NetAmount,
                    ["TransactionCurrency"] = order.Currency,
                    ["SalesDocumentRjcnReason"] = item.RejectionReason,
                    ["DeliveryStatus"] = store.DeliveryStatus(order, item),
                },
                new()
                {
                    ["to_ScheduleLine"] = item.Schedule.Select(line => new Entity(
                        "API_SALES_ORDER_SRV.A_SalesOrderScheduleLineType",
                        $"SalesOrder='{order.Number}',SalesOrderItem='{item.Number}',ScheduleLine='{line.Number}'",
                        new()
                        {
                            ["SalesOrder"] = order.Number,
                            ["SalesOrderItem"] = item.Number,
                            ["ScheduleLine"] = line.Number,
                            ["RequestedDeliveryDate"] = line.RequestedOn,
                            ["ConfirmedDeliveryDate"] = line.ConfirmedOn,
                            ["OrderQuantityUnit"] = item.Unit,
                            ["ScheduleLineOrderQuantity"] = line.Quantity,
                            ["ConfdOrderQtyByMatlAvailCheck"] = line.ConfirmedQuantity,
                        }, [])).ToList(),
                })).ToList(),
        });

    public static Entity Of(Delivery delivery) => new(
        "API_OUTBOUND_DELIVERY_SRV.A_OutbDeliveryHeaderType", $"'{delivery.Number}'",
        new()
        {
            ["DeliveryDocument"] = delivery.Number,
            ["SoldToParty"] = delivery.SoldTo,
            ["PlannedGoodsIssueDate"] = delivery.PlannedGoodsIssueOn,
            ["DeliveryDate"] = delivery.DeliverOn,
            ["ActualGoodsMovementDate"] = delivery.GoodsIssuedOn,
            ["OverallGoodsMovementStatus"] = delivery.GoodsIssuedOn is null ? "A" : "C",
            ["OverallProofOfDeliveryStatus"] = delivery.ReceivedOn is null ? "A" : "C",
            ["ProofOfDeliveryDate"] = delivery.ReceivedOn,
            ["LastChangeDate"] = delivery.ChangedOn,
        },
        new()
        {
            ["to_DeliveryDocumentItem"] = delivery.Items.Select(item => new Entity(
                "API_OUTBOUND_DELIVERY_SRV.A_OutbDeliveryItemType",
                $"DeliveryDocument='{delivery.Number}',DeliveryDocumentItem='{item.Number}'",
                new()
                {
                    ["DeliveryDocument"] = delivery.Number,
                    ["DeliveryDocumentItem"] = item.Number,
                    ["ReferenceSDDocument"] = item.OrderNumber,
                    ["ReferenceSDDocumentItem"] = item.OrderItemNumber,
                    ["Material"] = item.Material,
                    ["ActualDeliveryQuantity"] = item.Quantity,
                    ["DeliveryQuantityUnit"] = item.Unit,
                }, [])).ToList(),
        });
}
