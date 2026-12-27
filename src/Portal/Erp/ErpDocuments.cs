using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CustomerPortal.Erp;

public sealed record ErpOrder(string OrderNo, string SoldTo, string PurchaseOrder, DateOnly? OrderedOn, DateOnly? RequestedOn,
    string Currency, decimal NetTotal, DateTimeOffset ChangedAt, List<ErpOrderItem> Items);

public sealed record ErpOrderItem(string ItemNo, string Material, string Description, decimal Quantity, string Unit, decimal NetAmount,
    bool Cancelled, string DeliveryStatus, List<ErpScheduleLine> Schedule);

public sealed record ErpScheduleLine(string LineNo, DateOnly? RequestedOn, DateOnly? ConfirmedOn, decimal ConfirmedQuantity);

public sealed record ErpDelivery(string DeliveryNo, string SoldTo, DateOnly? PlannedGoodsIssueOn, DateOnly? DeliverOn,
    DateOnly? GoodsIssuedOn, DateOnly? ReceivedOn, DateOnly ChangedOn, List<ErpDeliveryItem> Items);

public sealed record ErpDeliveryItem(string ItemNo, string OrderNo, string OrderItemNo, decimal Quantity, string Unit);

/// <summary>One document does not make sense. The others of the same answer may.</summary>
public sealed class UnreadableDocumentException(string message) : Exception(message);

/// <summary>Reads the JSON format of OData V2. It guesses nothing: a value it does not understand is an error with a name.</summary>
public static partial class ErpReader
{
    public static ErpOrder Order(JsonElement json) => new(
        Key(json, "SalesOrder"), Key(json, "SoldToParty"), Text(json, "PurchaseOrderByCustomer"),
        Date(json, "SalesOrderDate"), Date(json, "RequestedDeliveryDate"),
        Key(json, "TransactionCurrency"), Decimal(json, "TotalNetAmount"),
        Time(json, "LastChangeDateTime") ?? throw new UnreadableDocumentException("LastChangeDateTime is empty"),
        Children(json, "to_Item").Select(item => new ErpOrderItem(
            Key(item, "SalesOrderItem"), Text(item, "Material"), Text(item, "SalesOrderItemText"),
            Decimal(item, "RequestedQuantity"), Text(item, "RequestedQuantityUnit"), Decimal(item, "NetAmount"),
            Text(item, "SalesDocumentRjcnReason") != "", Text(item, "DeliveryStatus"),
            Children(item, "to_ScheduleLine").Select(line => new ErpScheduleLine(
                Key(line, "ScheduleLine"), Date(line, "RequestedDeliveryDate"), Date(line, "ConfirmedDeliveryDate"),
                Decimal(line, "ConfdOrderQtyByMatlAvailCheck"))).ToList())).ToList());

    public static ErpDelivery Delivery(JsonElement json) => new(
        Key(json, "DeliveryDocument"), Key(json, "SoldToParty"),
        Date(json, "PlannedGoodsIssueDate"), Date(json, "DeliveryDate"),
        Date(json, "ActualGoodsMovementDate"), Text(json, "OverallProofOfDeliveryStatus") == "C" ? Date(json, "ProofOfDeliveryDate") : null,
        Date(json, "LastChangeDate") ?? throw new UnreadableDocumentException("LastChangeDate is empty"),
        Children(json, "to_DeliveryDocumentItem").Select(item => new ErpDeliveryItem(
            Key(item, "DeliveryDocumentItem"), Text(item, "ReferenceSDDocument"), Text(item, "ReferenceSDDocumentItem"),
            Decimal(item, "ActualDeliveryQuantity"), Text(item, "DeliveryQuantityUnit"))).ToList());

    public static string Key(JsonElement json, string name)
    {
        string value = Text(json, name);
        return value != "" ? value : throw new UnreadableDocumentException($"{name} is empty");
    }

    private static JsonElement Get(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) ? value
        : throw new UnreadableDocumentException($"{name} is missing");

    private static string Text(JsonElement json, string name)
    {
        var value = Get(json, name);
        string text = value.ValueKind switch
        {
            JsonValueKind.Null => "",
            JsonValueKind.String => value.GetString()!,
            _ => throw new UnreadableDocumentException($"{name} is not text"),
        };

        // PostgreSQL cannot store it, and no ERP field contains it.
        return text.Contains('\0') ? throw new UnreadableDocumentException($"{name} contains a null character") : text;
    }

    /// <summary>
    /// OData V2 sends decimals as text. They go into a decimal without passing through a double, and one that would not fit
    /// the column is refused, not rounded.
    /// </summary>
    private static decimal Decimal(JsonElement json, string name)
    {
        var value = Get(json, name);
        string raw = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
        if (!decimal.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal number))
        {
            throw new UnreadableDocumentException($"{name} is not a decimal: {Short(raw)}");
        }

        return decimal.Round(number, 3) == number && Math.Abs(number) < 10_000_000_000_000m
            ? number
            : throw new UnreadableDocumentException($"{name} does not fit 16 digits with 3 decimals: {Short(raw)}");
    }

    [GeneratedRegex(@"^/Date\((-?\d{1,15})(?:[+-]\d{4})?\)/$")]
    private static partial Regex DateFormat();

    private static DateTimeOffset? Time(JsonElement json, string name)
    {
        string text = Text(json, name);
        if (text == "")
        {
            return null;
        }

        var match = DateFormat().Match(text);
        try
        {
            // The number is always UTC. The offset after it only says where the value came from.
            return match.Success
                ? DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))
                : throw new UnreadableDocumentException($"{name} is not a date: {Short(text)}");
        }
        catch (ArgumentOutOfRangeException)
        {
            throw new UnreadableDocumentException($"{name} is outside the calendar: {Short(text)}");
        }
    }

    private static DateOnly? Date(JsonElement json, string name) => Time(json, name) is { } time ? DateOnly.FromDateTime(time.UtcDateTime) : null;

    private static IEnumerable<JsonElement> Children(JsonElement json, string name)
    {
        var list = Get(json, name);
        return list.ValueKind == JsonValueKind.Object && list.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array
            ? results.EnumerateArray()
            : throw new UnreadableDocumentException($"{name} was not sent along");
    }

    private static string Short(string text) => text.Length <= 40 ? text : text[..40] + "…";
}
