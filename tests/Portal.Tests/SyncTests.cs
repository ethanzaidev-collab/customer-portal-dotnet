using System.Net;
using System.Text.Json.Nodes;
using CustomerPortal.Data;
using ErpStandIn;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Tests;

/// <summary>
/// Acceptance: the portal keeps working when the ERP is slow, failing or gone, says how old the data is and catches up by itself.
/// And: an update that comes twice or in the wrong order still ends in the right state.
/// </summary>
public class SyncTests
{
    private static bool HasDate(SalesOrder o) => o.Items.All(i => i.RejectionReason == "" && i.Schedule[0].ConfirmedOn is not null);

    private static async Task<string?> Expected(Browser browser, string order) =>
        (await browser.GetAsync($"/api/orders/{order}")).Json.GetProperty("order").GetProperty("expectedOn").GetString();

    private static async Task<List<string>> Changes(Browser browser, string order) => (await browser.GetAsync($"/api/orders/{order}")).Json
        .GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("kind").GetString()!).ToList();

    // ---- the ERP is in trouble ----

    [Theory]
    [InlineData(Mode.Slow, "did not answer within")]
    [InlineData(Mode.Error, "status 503")]
    [InlineData(Mode.Down, "connection")]
    [InlineData(Mode.Cut, "connection")]
    [InlineData(Mode.WebPage, "not JSON")]
    public async Task The_portal_works_on_while_the_ERP_is_in_trouble_and_catches_up_afterwards(Mode trouble, string reason)
    {
        await using var world = await World.CreateAsync();
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        string order = world.OrderOf(SampleData.Brennholt, HasDate);
        var before = (await anna.GetAsync("/api/orders?show=all")).Json;
        string? expected = await Expected(anna, order);
        Assert.True(before.GetProperty("freshness").GetProperty("current").GetBoolean());

        world.Erp.MoveConfirmedDate(order, 5);
        world.ErpControls.Mode = trouble;
        world.Clock.Advance(TimeSpan.FromMinutes(7));
        Assert.False(await world.SyncAsync());

        // Pages open, quickly, with the last copy and its date.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var during = (await anna.GetAsync("/api/orders?show=all")).Json;
        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms");
        Assert.Equal(before.GetProperty("orders").GetArrayLength(), during.GetProperty("orders").GetArrayLength());
        Assert.False(during.GetProperty("freshness").GetProperty("current").GetBoolean());
        Assert.Equal(before.GetProperty("freshness").GetProperty("asOf").GetString(), during.GetProperty("freshness").GetProperty("asOf").GetString());
        Assert.Equal(expected, await Expected(anna, order));

        // Requests do not need the ERP at all, not even one about an order.
        Assert.Equal(HttpStatusCode.Created, (await anna.ReportAsync(order)).Status);
        var status = (await ines.GetAsync("/api/support/erp")).Json;
        Assert.Contains(reason, status.GetProperty("lastError").GetString());
        string? since = status.GetProperty("failingSince").GetString();
        world.Clock.Advance(TimeSpan.FromMinutes(1));
        await world.SyncAsync();
        Assert.Equal(since, (await ines.GetAsync("/api/support/erp")).Json.GetProperty("failingSince").GetString());

        world.ErpControls.Mode = Mode.Normal;
        Assert.True(await world.SyncAsync());
        Assert.True((await anna.GetAsync("/api/orders")).Json.GetProperty("freshness").GetProperty("current").GetBoolean());
        Assert.Equal(DateOnly.Parse(expected!).AddDays(5).ToString("yyyy-MM-dd"), await Expected(anna, order));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await ines.GetAsync("/api/support/erp")).Json.GetProperty("lastError").ValueKind);
    }

    [Fact]
    public async Task Before_the_ERP_was_ever_reached_the_portal_says_so_and_takes_requests()
    {
        await using var world = await World.CreateAsync(sync: false);
        world.ErpControls.Mode = Mode.Down;
        await world.SyncAsync();
        var anna = await world.SignInAsync(World.Anna);
        var freshness = (await anna.GetAsync("/api/orders")).Json.GetProperty("freshness");
        Assert.Equal(System.Text.Json.JsonValueKind.Null, freshness.GetProperty("asOf").ValueKind);
        Assert.False(freshness.GetProperty("current").GetBoolean());
        Assert.Equal(HttpStatusCode.Created, (await anna.ReportAsync()).Status);
    }

    [Fact]
    public async Task The_worker_catches_up_without_anybody_asking()
    {
        await using var world = await World.CreateAsync(sync: false, settings: new() { ["Erp:SyncEnabled"] = "true", ["Erp:SyncEverySeconds"] = "0.2" });
        world.ErpControls.Mode = Mode.Down;
        var anna = await world.SignInAsync(World.Anna);
        async Task<int> Total() => (await anna.GetAsync("/api/orders?show=all")).Json.GetProperty("total").GetInt32();
        await Task.Delay(600);
        Assert.Equal(0, await Total());

        world.ErpControls.Mode = Mode.Normal;
        for (int i = 0; i < 100 && await Total() < 14; i++)
        {
            await Task.Delay(100);
        }

        Assert.Equal(14, await Total());
    }

    [Fact]
    public async Task A_run_that_breaks_off_halfway_does_not_skip_anything()
    {
        await using var world = await World.CreateAsync(settings: new() { ["Erp:PageSize"] = "10" });
        var anna = await world.SignInAsync(World.Anna);
        string order = world.OrderOf(SampleData.Brennholt, HasDate);
        string? expected = await Expected(anna, order);
        world.Erp.MoveConfirmedDate(order, 5);
        string delivery = world.Erp.Read((_, deliveries) => deliveries.First(d => d.GoodsIssuedOn is null && d.SoldTo == SampleData.Brennholt).Items[0].OrderNumber);
        world.Erp.Ship(delivery);

        // Orders come through, deliveries do not.
        world.ErpControls.BeforeAnswer = path =>
        {
            world.ErpControls.Mode = path.Contains("DELIVERY") ? Mode.Cut : Mode.Normal;
            return Task.CompletedTask;
        };
        Assert.False(await world.SyncAsync());
        Assert.NotEqual(expected, await Expected(anna, order)); // what did arrive is used
        Assert.NotEqual("shipped", (await anna.GetAsync($"/api/orders/{delivery}")).Json.GetProperty("order").GetProperty("stage").GetString());

        world.ErpControls.BeforeAnswer = null;
        world.ErpControls.Mode = Mode.Normal;
        Assert.True(await world.SyncAsync());
        Assert.Equal("shipped", (await anna.GetAsync($"/api/orders/{delivery}")).Json.GetProperty("order").GetProperty("stage").GetString());
    }

    // ---- twice, and in the wrong order ----

    [Fact]
    public async Task The_same_update_again_changes_nothing_and_is_announced_once()
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        string order = world.OrderOf(SampleData.Brennholt, o => HasDate(o) && o.Items.Count == 2);
        world.Erp.MoveConfirmedDate(order, 5);
        for (int i = 0; i < 4; i++)
        {
            await world.SyncAsync(); // the overlap makes every run bring it again
        }

        Assert.Equal(["confirmedDateMoved", "confirmedDateMoved"], await Changes(anna, order)); // one per item
        string shipped = world.Erp.Read((_, deliveries) => deliveries.First(d => d.GoodsIssuedOn is null && d.SoldTo == SampleData.Brennholt).Items[0].OrderNumber);
        world.Erp.Ship(shipped);
        for (int i = 0; i < 4; i++)
        {
            await world.SyncAsync();
        }

        Assert.Equal(["deliveryShipped"], await Changes(anna, shipped));
    }

    [Theory]
    [InlineData("SALES_ORDER")]
    [InlineData("DELIVERY")]
    public async Task An_older_answer_that_arrives_later_does_not_win(string heldBack)
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        string order = world.OrderOf(SampleData.Brennholt, HasDate);
        string other = world.Erp.Read((_, deliveries) => deliveries.First(d => d.GoodsIssuedOn is null && d.SoldTo == SampleData.Brennholt).Items[0].OrderNumber);
        string delivery = world.Erp.Read((_, deliveries) => deliveries.Single(d => d.Items.Any(i => i.OrderNumber == other)).Number);

        // Both runs of today, so the deliveries carry the same change date and only the order of the questions can decide.
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        world.Erp.Edit((_, deliveries) => deliveries.Single(d => d.Number == delivery).ChangedOn = today);
        world.Erp.MoveConfirmedDate(order, 1);
        string? early = await Expected(anna, order);

        // The first run reads the old state, and that answer is held back ...
        var (held, release) = (new TaskCompletionSource(), new TaskCompletionSource());
        int waiting = 0;
        world.ErpControls.BeforeAnswer = async path =>
        {
            if (path.Contains(heldBack) && Interlocked.Increment(ref waiting) == 1)
            {
                held.SetResult();
                await release.Task;
            }
        };
        var slow = SlowRunAsync(world);
        await held.Task;

        // ... while the ERP goes on and a second run brings the new state.
        world.Erp.MoveConfirmedDate(order, 10);
        world.Erp.Ship(other);
        Assert.True(await world.SyncAsync());
        release.SetResult();
        Assert.True(await slow);

        Assert.Equal(DateOnly.Parse(early!).AddDays(11).ToString("yyyy-MM-dd"), await Expected(anna, order));
        Assert.Equal("shipped", (await anna.GetAsync($"/api/orders/{other}")).Json.GetProperty("order").GetProperty("stage").GetString());
        Assert.Equal(1, (await Changes(anna, other)).Count(c => c == "deliveryShipped"));
    }

    [Fact]
    public void A_later_change_date_wins_and_within_the_same_one_the_later_question()
    {
        var day = new DateOnly(2026, 12, 27);
        Assert.True(Erp.ErpCopy.IsNewer(day.AddDays(1), 1, day, 9)); // the first question was simply answered last
        Assert.False(Erp.ErpCopy.IsNewer(day, 9, day.AddDays(1), 1));
        Assert.True(Erp.ErpCopy.IsNewer(day, 2, day, 1));
        Assert.False(Erp.ErpCopy.IsNewer(day, 1, day, 2));
        Assert.False(Erp.ErpCopy.IsNewer(day, 1, day, 1));
    }

    private static Task<bool> SlowRunAsync(World world) => Task.Run(world.SyncAsync);

    [Fact]
    public async Task Every_order_of_arrival_of_the_same_answers_ends_in_the_same_state()
    {
        await using var world = await World.CreateAsync(sync: false);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var time = DateTimeOffset.UtcNow;

        // Four states of one delivery on one day, and of one order, in the order in which they were asked for.
        Erp.ErpDelivery Delivery(int state) => new("D1", SampleData.Brennholt, today, today, state >= 3 ? today : null, state >= 4 ? today : null, today,
            [new("10", "O1", "10", state >= 2 ? 6 : 4, "PC")]);
        Erp.ErpOrder Order(int state) => new("O1", SampleData.Brennholt, "PO", today, today, "EUR", 100 + state, time.AddSeconds(state / 2),
            [new("10", "M", "Rail", 6, "PC", 100 + state, false, "A", [new("1", today, today.AddDays(state), 6)])]);

        foreach (var arrival in Permutations([1, 2, 3, 4]))
        {
            using var db = world.Truth();
            await db.Orders.ExecuteDeleteAsync();
            await db.Deliveries.ExecuteDeleteAsync();
            var copy = new Erp.ErpCopy(db, time, firstImport: false);
            foreach (int state in arrival.Concat(arrival)) // and everything twice
            {
                await copy.OrderAsync(Order(state), state, default);
                await copy.DeliveryAsync(Delivery(state), state, default);
            }

            var order = await db.Orders.Include(o => o.Items).ThenInclude(i => i.Schedule).AsNoTracking().SingleAsync();
            var delivery = await db.Deliveries.Include(d => d.Items).AsNoTracking().SingleAsync();
            string label = string.Join(",", arrival);
            Assert.True(order.NetTotal == 104 && order.Items[0].Schedule[0].ConfirmedOn == today.AddDays(4) && order.Stage == Stage.Delivered, label);
            Assert.True(delivery.ReceivedOn == today && delivery.Items[0].Quantity == 6 && delivery.ReadNo == 4, label);
        }
    }

    private static IEnumerable<int[]> Permutations(int[] items) => items.Length <= 1 ? [items]
        : items.SelectMany(first => Permutations(items.Where(i => i != first).ToArray()).Select(rest => (int[])[first, .. rest]));

    [Fact]
    public async Task Two_portals_that_copy_at_the_same_time_do_not_get_in_each_others_way()
    {
        await using var world = await World.CreateAsync(sync: false);
        Assert.All(await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => SlowRunAsync(world))), Assert.True);
        using var truth = world.Truth();
        Assert.Equal(world.Erp.Read((orders, _) => orders.Count), await truth.Orders.CountAsync());
        Assert.Equal(world.Erp.Read((_, deliveries) => deliveries.Count), await truth.Deliveries.CountAsync());
        Assert.Equal(0, await truth.OrderChanges.CountAsync());
    }

    // ---- finding every change ----

    [Fact]
    public async Task A_document_that_shows_up_late_with_an_earlier_date_is_still_found()
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        string order = world.OrderOf(SampleData.Brennholt, HasDate);
        string? expected = await Expected(anna, order);
        world.Erp.Edit((orders, _) =>
        {
            var changed = orders.Single(o => o.Number == order);
            changed.Items.ForEach(i => i.Schedule[0].ConfirmedOn = i.Schedule[0].ConfirmedOn!.Value.AddDays(2));
            changed.ChangedAt = DateTimeOffset.UtcNow.AddMinutes(-4); // set before the last run, committed after it
        });
        await world.SyncAsync();
        Assert.Equal(DateOnly.Parse(expected!).AddDays(2).ToString("yyyy-MM-dd"), await Expected(anna, order));
    }

    [Fact]
    public async Task After_the_first_run_only_changes_are_asked_for()
    {
        await using var world = await World.CreateAsync();
        world.ErpControls.Requests.Clear();
        await world.SyncAsync();
        var asked = world.ErpControls.Requests.ToList();
        Assert.All(asked, r => Assert.Contains(r.Contains("DELIVERY") ? "LastChangeDate ge datetime'" : "LastChangeDateTime ge datetimeoffset'", r));
        Assert.True(asked.Count <= 4, string.Join("\n", asked));
    }

    [Fact]
    public async Task Yesterdays_deliveries_are_asked_for_again_because_the_ERP_may_live_in_another_time_zone()
    {
        await using var world = await World.CreateAsync();
        world.ErpControls.Requests.Clear();
        await world.SyncAsync();
        string day = DateTime.UtcNow.AddMinutes(-5).AddDays(-1).ToString("yyyy-MM-dd");
        Assert.Contains(world.ErpControls.Requests, r => r.Contains($"LastChangeDate ge datetime'{day}T00:00:00'"));
    }

    [Theory]
    [InlineData(7, 1000)]
    [InlineData(50, 3)] // the server sends less than was asked for
    [InlineData(1, 1000)]
    public async Task Every_page_size_brings_every_document(int pageSize, int serverLimit)
    {
        await using var world = await World.CreateAsync(sync: false, settings: new() { ["Erp:PageSize"] = pageSize.ToString() });
        world.ErpControls.MaxPageSize = serverLimit;
        Assert.True(await world.SyncAsync());
        Assert.Equal(46, await world.Truth().Orders.CountAsync());
    }

    [Fact]
    public async Task An_ERP_that_sends_the_same_page_forever_is_not_followed_forever()
    {
        await using var world = await World.CreateAsync(sync: false);
        JsonNode? first = null;
        world.ErpControls.Tamper = body =>
        {
            first ??= body["d"]!.DeepClone();
            body["d"] = first.DeepClone();
        };
        Assert.False(await world.SyncAsync().WaitAsync(TimeSpan.FromSeconds(20)));
    }

    // ---- documents that vanish or make no sense ----

    [Fact]
    public async Task A_deleted_delivery_disappears_with_the_next_full_pass()
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        var (number, order) = world.Erp.Read((_, deliveries) => deliveries.Where(d => d.GoodsIssuedOn is null && d.SoldTo == SampleData.Brennholt)
            .Select(d => (d.Number, d.Items[0].OrderNumber)).First());
        world.Erp.Edit((_, deliveries) => deliveries.RemoveAll(d => d.Number == number));
        await world.SyncAsync();
        async Task<string?> StageNow() => (await anna.GetAsync($"/api/orders/{order}")).Json.GetProperty("order").GetProperty("stage").GetString();
        Assert.Equal("inPreparation", await StageNow()); // no change date tells

        world.Clock.Advance(TimeSpan.FromMinutes(61));
        await world.SyncAsync();
        Assert.Equal("confirmed", await StageNow());
        Assert.Equal(["deliveryWithdrawn"], await Changes(anna, order));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_empty_answer_does_not_wipe_the_portal(bool everything)
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        world.Erp.Edit((orders, _) =>
        {
            int remove = everything ? orders.Count : orders.Count * 2 / 3;
            orders.RemoveRange(0, remove);
        });
        world.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.False(await world.SyncAsync());
        Assert.Equal(14, (await anna.GetAsync("/api/orders?show=all")).Json.GetProperty("total").GetInt32());
        Assert.Contains("Nothing was removed", (await (await world.SignInAsync(World.Ines)).GetAsync("/api/support/erp")).Text);
    }

    [Theory]
    [InlineData("TotalNetAmount", "12,50", "not a decimal")]
    [InlineData("TotalNetAmount", "1.0001", "does not fit")]
    [InlineData("TotalNetAmount", "1e3", "not a decimal")]
    [InlineData("TotalNetAmount", "99999999999999.000", "does not fit")]
    [InlineData("RequestedDeliveryDate", "2026-12-24", "not a date")]
    [InlineData("LastChangeDateTime", null, "is empty")]
    [InlineData("SoldToParty", "", "is empty")]
    [InlineData("PurchaseOrderByCustomer", "a\0b", "null character")]
    public async Task One_unreadable_order_is_set_aside_and_named_and_the_rest_arrives(string field, string? value, string message)
    {
        await using var world = await World.CreateAsync();
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        string bad = world.OrderOf(SampleData.Brennholt, HasDate);
        string good = world.OrderOf(SampleData.Brennholt, o => HasDate(o) && o.Number != bad);
        var (badBefore, goodBefore) = (await Expected(anna, bad), await Expected(anna, good));
        world.Erp.MoveConfirmedDate(bad, 4);
        world.Erp.MoveConfirmedDate(good, 4);
        world.ErpControls.Tamper = body => Each(body, order =>
        {
            if ((string?)order["SalesOrder"] == bad)
            {
                order[field] = value;
            }
        });

        Assert.True(await world.SyncAsync());
        Assert.NotEqual(goodBefore, await Expected(anna, good));
        Assert.Equal(badBefore, await Expected(anna, bad));
        var problem = Assert.Single((await ines.GetAsync("/api/support/erp")).Json.GetProperty("problems").EnumerateArray());
        Assert.Equal(bad, problem.GetProperty("documentNo").GetString());
        Assert.Contains(field, problem.GetProperty("message").GetString());
        Assert.Contains(message, problem.GetProperty("message").GetString());

        // The customer is told that this order is behind, and nothing about why.
        var seen = await anna.GetAsync($"/api/orders/{bad}");
        Assert.True(seen.Json.GetProperty("updateUnreadable").GetBoolean());
        Assert.DoesNotContain(message, seen.Text);
        Assert.False((await anna.GetAsync($"/api/orders/{good}")).Json.GetProperty("updateUnreadable").GetBoolean());

        // Long after its change date has left the window, it is still asked for by number.
        world.ErpControls.Tamper = null;
        using (var truth = world.Truth())
        {
            await truth.SyncStates.ExecuteUpdateAsync(s => s.SetProperty(x => x.ChangedSince, DateTimeOffset.UtcNow.AddDays(2)));
        }

        Assert.True(await world.SyncAsync());
        Assert.NotEqual(badBefore, await Expected(anna, bad));
        Assert.False((await anna.GetAsync($"/api/orders/{bad}")).Json.GetProperty("updateUnreadable").GetBoolean());
    }

    private static void Each(JsonObject body, Action<JsonObject> change)
    {
        var d = body["d"]!.AsObject();
        foreach (var document in d["results"]?.AsArray().Select(r => r!.AsObject()).ToList() ?? [d])
        {
            change(document);
        }
    }

    // ---- what the customer reads under "What changed" ----

    [Fact]
    public async Task A_delivery_is_announced_as_shipped_once_and_as_received_once()
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        string order = world.Erp.Read((_, deliveries) => deliveries.First(d => d.GoodsIssuedOn is null && d.SoldTo == SampleData.Brennholt).Items[0].OrderNumber);
        world.Erp.Ship(order);
        await world.SyncAsync();
        world.Erp.Edit((_, deliveries) => deliveries.Single(d => d.Items[0].OrderNumber == order).ReceivedOn = DateOnly.FromDateTime(DateTime.UtcNow));
        await world.SyncAsync();
        await world.SyncAsync();
        Assert.Equal(["deliveryReceived", "deliveryShipped"], await Changes(anna, order)); // the latest first
        Assert.Equal("delivered", (await anna.GetAsync($"/api/orders/{order}")).Json.GetProperty("order").GetProperty("stage").GetString());
    }

    [Fact]
    public async Task A_cancelled_item_and_a_changed_quantity_are_announced()
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        string order = world.OrderOf(SampleData.Brennholt, o => HasDate(o) && world.Erp.DeliveryStatus(o) == "A" && o.Items.Count > 2);
        world.Erp.CancelItem(order, "10");
        world.Erp.Edit((orders, _) => orders.Single(o => o.Number == order).Items[1].Quantity += 0.125m);
        await world.SyncAsync();
        var seen = (await anna.GetAsync($"/api/orders/{order}")).Json;
        Assert.Equal(["itemCancelled", "quantityChanged"], (await Changes(anna, order)).Order());
        Assert.Equal("cancelled", seen.GetProperty("items")[0].GetProperty("stage").GetString());
    }
}
