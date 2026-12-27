using System.Text.Json;
using CustomerPortal.Data;
using CustomerPortal.Erp;
using ErpStandIn;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Tests;

/// <summary>Acceptance: amounts and quantities never pass through a floating point number, from the ERP to the browser.</summary>
public class ExactNumbersTests
{
    [Theory]
    [InlineData("9999999999999.999")] // as a double, it survives neither a sum nor a round trip through JavaScript
    [InlineData("0.001")]
    [InlineData("1234567890123.457")]
    [InlineData("100")]
    public async Task An_amount_arrives_in_the_browser_digit_by_digit(string amount)
    {
        await using var world = await World.CreateAsync(sync: false);
        string number = world.OrderOf(SampleData.Brennholt);
        decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        world.Erp.Edit((orders, _) =>
        {
            var order = orders.Single(o => o.Number == number);
            order.Items.RemoveRange(1, order.Items.Count - 1);
            order.Items[0].NetAmount = value;
        });
        await world.SyncAsync();
        Assert.Equal(value, (await world.Truth().Orders.SingleAsync(o => o.OrderNo == number)).NetTotal);
        var seen = (await (await world.SignInAsync(World.Anna)).GetAsync($"/api/orders/{number}")).Json.GetProperty("order").GetProperty("netTotal");
        Assert.Equal((JsonValueKind.String, amount), (seen.ValueKind, seen.GetString()));
    }

    [Fact]
    public async Task No_column_and_no_property_is_a_floating_point_number()
    {
        await using var world = await World.CreateAsync(sync: false);
        await using var connection = await world.RawAsync();
        await using var command = new Npgsql.NpgsqlCommand(
            "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND data_type IN ('real', 'double precision', 'money')", connection);
        Assert.Equal(0L, await command.ExecuteScalarAsync());

        var floating = typeof(PortalApp).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("CustomerPortal", StringComparison.Ordinal) == true && t != typeof(ErpOptions))
            .SelectMany(t => t.GetProperties().Select(p => (Type: t, Property: p)))
            .Where(x => (Nullable.GetUnderlyingType(x.Property.PropertyType) ?? x.Property.PropertyType) is var p && (p == typeof(double) || p == typeof(float)))
            .Select(x => $"{x.Type.Name}.{x.Property.Name}");
        Assert.Equal(["ErpStatus.SyncEverySeconds"], floating);
    }

    [Fact]
    public async Task Every_number_a_customer_sees_equals_the_ERPs()
    {
        await using var world = await World.CreateAsync();
        var browser = await world.SignInAsync(World.Yuki);
        foreach (var order in world.Erp.Read((orders, _) => orders.Where(o => o.SoldTo == SampleData.Kelpin).ToList()))
        {
            var seen = (await browser.GetAsync($"/api/orders/{order.Number}")).Json;
            static decimal Read(JsonElement e, string name) => decimal.Parse(e.GetProperty(name).GetString()!, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(order.NetTotal, Read(seen.GetProperty("order"), "netTotal"));
            Assert.Equal(order.Items.Select(i => (i.Quantity, i.NetAmount)), seen.GetProperty("items").EnumerateArray().Select(i => (Read(i, "quantity"), Read(i, "netAmount"))));
        }
    }
}
