using CustomerPortal.Data;
using CustomerPortal.Orders;

namespace CustomerPortal.Tests;

/// <summary>How far an item has come. Quantities are decimals all the way: 0.1 + 0.2 has to be 0.3.</summary>
public class ProgressTests
{
    private static readonly DateOnly Today = new(2026, 12, 27);

    private static OrderItem Item(decimal quantity, string unit = "PC", decimal? confirmed = null, DateOnly? confirmedOn = null, DateOnly? requestedOn = null, bool cancelled = false, string erp = "A") => new()
    {
        OrderNo = "1",
        ItemNo = "10",
        Material = "M",
        Description = "D",
        Quantity = quantity,
        Unit = unit,
        NetAmount = 1,
        Cancelled = cancelled,
        ErpDeliveryStatus = erp,
        Schedule = [new() { OrderNo = "1", ItemNo = "10", LineNo = "1", RequestedOn = requestedOn ?? Today.AddDays(5), ConfirmedOn = confirmedOn ?? Today.AddDays(5), ConfirmedQuantity = confirmed ?? quantity }],
    };

    private static DeliveryItem Line(decimal quantity, DateOnly? issued, DateOnly? received = null, string unit = "PC", string item = "10") => new()
    {
        DeliveryNo = "8",
        ItemNo = "10",
        OrderNo = "1",
        OrderItemNo = item,
        Quantity = quantity,
        Unit = unit,
        Delivery = new() { DeliveryNo = "8", CompanyNo = "C", ChangedOn = Today, ReadNo = 1, GoodsIssuedOn = issued, ReceivedOn = received },
    };

    private static ItemProgress Of(OrderItem item, params DeliveryItem[] lines) => DeliveryProgress.OfItem(item, null, lines, Today);

    [Fact]
    public void Three_part_deliveries_of_a_tenth_add_up_exactly()
    {
        var item = Item(0.3m, "M");
        Assert.Equal(Stage.Shipped, Of(item, Line(0.1m, Today, unit: "M"), Line(0.1m, Today, unit: "M"), Line(0.1m, Today, unit: "M")).Stage);
        Assert.Equal(Stage.PartlyShipped, Of(item, Line(0.1m, Today, unit: "M"), Line(0.199m, Today, unit: "M")).Stage);
    }

    [Fact]
    public void Stages_follow_from_what_was_confirmed_prepared_shipped_and_received()
    {
        Assert.Equal(Stage.Unconfirmed, Of(Item(4, confirmed: 0)).Stage);
        Assert.Equal(Stage.PartlyConfirmed, Of(Item(4, confirmed: 3)).Stage);
        Assert.Equal(Stage.Confirmed, Of(Item(4)).Stage);
        Assert.Equal(Stage.InPreparation, Of(Item(4), Line(4, null)).Stage);
        Assert.Equal(Stage.PartlyShipped, Of(Item(4), Line(3, Today), Line(1, null)).Stage);
        Assert.Equal(Stage.Shipped, Of(Item(4), Line(3, Today, Today), Line(1, Today)).Stage);
        Assert.Equal(Stage.Delivered, Of(Item(4), Line(3, Today, Today), Line(1, Today, Today)).Stage);
        Assert.Equal(Stage.Cancelled, Of(Item(4, cancelled: true), Line(4, Today)).Stage);
        Assert.Equal((3m, 1m), (Of(Item(4), Line(3, Today), Line(1, null)).Shipped!.Value, Of(Item(4), Line(3, Today), Line(1, null)).InPreparation!.Value));
    }

    [Fact]
    public void Boxes_are_not_subtracted_from_pieces()
    {
        var progress = Of(Item(12, erp: "B"), Line(12, Today, unit: "CAR"));
        Assert.Equal((Stage.PartlyShipped, null), (progress.Stage, progress.Shipped));
        Assert.Equal(Stage.Shipped, Of(Item(12, erp: "C"), Line(1, Today, unit: "CAR")).Stage);
    }

    [Fact]
    public void Late_means_later_than_asked_for_or_past_the_day_it_was_promised()
    {
        Assert.False(Of(Item(4)).Late);
        Assert.True(Of(Item(4, confirmedOn: Today.AddDays(6))).Late);
        Assert.True(Of(Item(4, requestedOn: Today.AddDays(-1), confirmedOn: Today.AddDays(-1))).Late);
        Assert.False(Of(Item(4, requestedOn: Today, confirmedOn: Today)).Late); // the day is not over
        Assert.True(Of(Item(4, confirmed: 0, requestedOn: Today.AddDays(-1))).Late);
        Assert.False(Of(Item(4, requestedOn: Today.AddDays(-9), confirmedOn: Today.AddDays(-2)), Line(4, Today)).Late); // it is on its way
        Assert.False(Of(Item(4, confirmedOn: Today.AddDays(6), cancelled: true)).Late);
    }

    [Fact]
    public void Item_numbers_match_with_and_without_leading_zeros()
    {
        Assert.Single(DeliveryProgress.For(Item(4), [Line(4, Today, item: "000010"), Line(4, Today, item: "100")]));
    }

    [Theory]
    [InlineData(Stage.Shipped, Stage.Shipped, Stage.Delivered)]
    [InlineData(Stage.Delivered, Stage.Delivered, Stage.Cancelled)]
    [InlineData(Stage.PartlyShipped, Stage.Shipped, Stage.Confirmed)]
    [InlineData(Stage.InPreparation, Stage.InPreparation, Stage.Unconfirmed)]
    [InlineData(Stage.PartlyConfirmed, Stage.Confirmed, Stage.Unconfirmed)]
    [InlineData(Stage.Confirmed, Stage.Confirmed, Stage.Cancelled)]
    [InlineData(Stage.Unconfirmed, Stage.Unconfirmed, Stage.Unconfirmed)]
    [InlineData(Stage.Cancelled, Stage.Cancelled, Stage.Cancelled)]
    public void An_order_is_as_far_as_its_items(Stage order, Stage first, Stage second) =>
        Assert.Equal(order, DeliveryProgress.OfOrder([first, second]));
}
