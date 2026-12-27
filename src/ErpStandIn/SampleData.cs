namespace ErpStandIn;

/// <summary>
/// Invented orders for four invented companies, laid out around the day the stand-in starts for the first time.
/// The same day always gives the same data.
/// </summary>
public static class SampleData
{
    public const string Brennholt = "10100001";
    public const string Tessalo = "10100002";
    public const string Kelpin = "10100003";
    public const string Marrowby = "10100004";

    private sealed record Product(string Material, string Text, string Unit, decimal Price, decimal[] Quantities);

    private static readonly Product[] Catalogue =
    [
        new("TL-R25-2000", "Profile rail 25, 2,000 mm", "PC", 86.40m, [4, 8, 12, 24]),
        new("TL-R35-3000", "Profile rail 35, 3,000 mm", "PC", 171.25m, [2, 6, 10]),
        new("TL-C25-H", "Carriage 25, heavy preload", "PC", 64.90m, [8, 16, 32, 48]),
        new("TL-C35-S", "Carriage 35, standard preload", "PC", 92.15m, [4, 12, 20]),
        new("TL-GR-M4", "Gear rack module 4, cut to length", "M", 58.75m, [2.5m, 7.25m, 12.125m]),
        new("TL-BS-3210", "Ball screw 32 x 10, 1,500 mm", "PC", 312.00m, [1, 2, 4]),
        new("TL-ES-25", "End seal set 25", "PC", 7.35m, [20, 50, 100]),
        new("TL-LG-2", "Rail grease, lithium", "KG", 18.42m, [1.5m, 5m, 12.75m]),
        new("TL-CV-35", "Cover strip 35", "M", 11.05m, [6.5m, 18m, 30.75m]),
        new("TL-LB-01", "Central lubrication block", "PC", 148.60m, [1, 2, 3]),
    ];

    private enum Life { Received, Shipped, PartlyShipped, Preparing, Confirmed, Later, PartlyConfirmed, Unconfirmed, Overdue, ItemCancelled }

    private static readonly Life[] Lives =
    [
        Life.Later, Life.Preparing, Life.Received, Life.PartlyShipped, Life.Confirmed, Life.Shipped, Life.Overdue,
        Life.Received, Life.PartlyConfirmed, Life.Confirmed, Life.ItemCancelled, Life.Received, Life.Unconfirmed, Life.Shipped,
    ];

    public static (List<SalesOrder> Orders, List<Delivery> Deliveries) Create(DateOnly today)
    {
        var orders = new List<SalesOrder>();
        var deliveries = new List<Delivery>();
        var random = new Lottery(20261227);
        (string SoldTo, string Currency, string PoPrefix, decimal Rate, int Count)[] customers =
        [
            (Brennholt, "EUR", "BM-26-", 1m, 14),
            (Tessalo, "USD", "PO/TES/", 1.16m, 12),
            (Kelpin, "JPY", "KR", 180m, 9),
            (Marrowby, "GBP", "MC-", 0.87m, 11),
        ];

        for (int c = 0; c < customers.Length; c++)
        {
            var customer = customers[c];
            for (int n = 0; n < customer.Count; n++)
            {
                var life = Lives[(n + c * 3) % Lives.Length];
                string number = (12400101 + c * 100 + n).ToString();
                orders.Add(CreateOrder(number, customer.SoldTo, $"{customer.PoPrefix}{4107 + c * 211 + n * 7}",
                    customer.Currency, customer.Rate, life, today, random, deliveries));
            }
        }

        return (orders, deliveries);
    }

    private static SalesOrder CreateOrder(string number, string soldTo, string purchaseOrder, string currency, decimal rate,
        Life life, DateOnly today, Lottery random, List<Delivery> deliveries)
    {
        int requestedIn = life switch
        {
            Life.Received => -random.Next(12, 30),
            Life.Shipped => -random.Next(1, 4),
            Life.PartlyShipped => -random.Next(0, 5),
            Life.Preparing => random.Next(2, 5),
            Life.Overdue => -random.Next(6, 11),
            Life.Later => random.Next(3, 9),
            Life.Unconfirmed => random.Next(20, 28),
            _ => random.Next(8, 24),
        };
        var requested = today.AddDays(requestedIn);
        var ordered = requested.AddDays(-random.Next(24, 40));
        if (ordered >= today)
        {
            ordered = today.AddDays(-1);
        }

        var items = new List<SalesOrderItem>();
        int count = random.Next(2, 5);
        int first = random.Next(0, Catalogue.Length);
        for (int i = 0; i < count; i++)
        {
            var product = Catalogue[(first + i * 3) % Catalogue.Length];
            decimal quantity = product.Quantities[random.Next(0, product.Quantities.Length)];
            decimal net = decimal.Round(quantity * product.Price * rate, currency == "JPY" ? 0 : 2, MidpointRounding.AwayFromZero);
            decimal confirmed = life switch
            {
                Life.Unconfirmed => 0,
                Life.PartlyConfirmed when i == 0 => decimal.Floor(quantity / 2),
                _ => quantity,
            };
            DateOnly? confirmedOn = confirmed == 0 ? null
                : life == Life.Later && i % 2 == 0 ? requested.AddDays(random.Next(6, 15))
                : life == Life.PartlyConfirmed && i == 0 ? requested.AddDays(4)
                : requested;
            items.Add(new SalesOrderItem
            {
                Number = ((i + 1) * 10).ToString(),
                Material = product.Material,
                Text = product.Text,
                Quantity = quantity,
                Unit = product.Unit,
                NetAmount = net,
                RejectionReason = life == Life.ItemCancelled && i == 1 ? "Z1" : "",
                Schedule =
                [
                    new ScheduleLine
                    {
                        Number = "1", RequestedOn = requested, ConfirmedOn = confirmedOn, Quantity = quantity, ConfirmedQuantity = confirmed,
                    },
                ],
            });
        }

        var changed = ordered;
        if (life is Life.Received or Life.Shipped or Life.PartlyShipped or Life.Preparing)
        {
            var shippedItems = life == Life.PartlyShipped ? items.Take(1) : items;
            DateOnly? issued = life == Life.Preparing ? null : requested.AddDays(-1);
            var delivery = new Delivery
            {
                Number = (80010001 + deliveries.Count).ToString(),
                SoldTo = soldTo,
                PlannedGoodsIssueOn = requested.AddDays(-1),
                DeliverOn = requested,
                GoodsIssuedOn = issued,
                ReceivedOn = life == Life.Received ? requested.AddDays(1) : null,
                ChangedOn = life == Life.Received ? requested.AddDays(1) : issued ?? today.AddDays(-1),
                Items = shippedItems.Select((item, i) => new DeliveryItem
                {
                    Number = ((i + 1) * 10).ToString(),
                    OrderNumber = number,
                    OrderItemNumber = item.Number,
                    Material = item.Material,
                    Quantity = life == Life.PartlyShipped && item.Unit == "PC" && item.Quantity > 1 ? decimal.Floor(item.Quantity / 2) : item.Quantity,
                    Unit = item.Unit,
                }).ToList(),
            };
            deliveries.Add(delivery);
            changed = issued ?? changed;
        }

        return new SalesOrder
        {
            Number = number,
            SoldTo = soldTo,
            PurchaseOrder = purchaseOrder,
            OrderedOn = ordered,
            RequestedOn = requested,
            Currency = currency,
            ChangedAt = new DateTimeOffset(changed.ToDateTime(new TimeOnly(random.Next(7, 17), random.Next(0, 60), random.Next(0, 60))), TimeSpan.Zero),
            Items = items,
        };
    }

    /// <summary>A small generator of our own: System.Random does not promise the same sequence in the next .NET version.</summary>
    private sealed class Lottery(uint seed)
    {
        private uint _state = seed;

        public int Next(int from, int below)
        {
            _state ^= _state << 13;
            _state ^= _state >> 17;
            _state ^= _state << 5;
            return from + (int)(_state % (uint)(below - from));
        }
    }
}
