using System.Net;
using ErpStandIn;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CustomerPortal.Tests;

/// <summary>
/// Acceptance: a customer sees nothing of another company. Not a list of attacks somebody thought of, but every address the
/// portal has, called by every kind of visitor with every number that belongs to somebody else.
/// </summary>
public class IsolationTests
{
    private enum For { Everybody, Customers, Support, SignedIn }

    /// <summary>Every address with who may use it. A new one that is missing here fails the test.</summary>
    private static readonly Dictionary<string, For> Addresses = new()
    {
        ["GET /api/session"] = For.Everybody,
        ["POST /api/session"] = For.Everybody,
        ["DELETE /api/session"] = For.Everybody,
        ["GET /api/demo-accounts"] = For.Everybody,
        ["GET /health"] = For.Everybody,
        ["* /api/{**rest}"] = For.Everybody,
        ["GET /api/orders"] = For.Customers,
        ["GET /api/orders/{orderNo}"] = For.SignedIn,
        ["GET /api/requests"] = For.Customers,
        ["GET /api/requests/{number:int}"] = For.Customers,
        ["POST /api/requests"] = For.Customers,
        ["POST /api/requests/{number:int}/replies"] = For.Customers,
        ["GET /api/support/requests"] = For.Support,
        ["GET /api/support/requests/{number:int}"] = For.Support,
        ["POST /api/support/requests/{number:int}/updates"] = For.Support,
        ["GET /api/support/colleagues"] = For.Support,
        ["GET /api/support/erp"] = For.Support,
    };

    private static IEnumerable<string> RealAddresses(World world) => world.Portal.Services.GetRequiredService<EndpointDataSource>().Endpoints
        .OfType<RouteEndpoint>()
        .Where(e => e.RoutePattern.RawText != "{*path:nonfile}")
        .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
            .Select(m => $"{m} /{e.RoutePattern.RawText!.Trim('/')}"));

    [Fact]
    public async Task Every_address_is_known_and_open_only_to_whom_it_is_meant_for()
    {
        await using var world = await World.CreateAsync();
        world.Open(); // starts the host
        Assert.Equal(Addresses.Keys.Order(), RealAddresses(world).Order());

        var visitors = new (string Name, Browser Browser, For[] May)[]
        {
            ("nobody", world.Open(), [For.Everybody]),
            ("customer", await world.SignInAsync(World.Marco), [For.Everybody, For.SignedIn, For.Customers]),
            ("support", await world.SignInAsync(World.Ines), [For.Everybody, For.SignedIn, For.Support]),
        };
        foreach (var (address, meantFor) in Addresses.Where(a => a.Value != For.Everybody))
        {
            var (method, path) = (address.Split(' ')[0], address.Split(' ')[1]);
            string url = path.Replace("{orderNo}", world.OrderOf(SampleData.Tessalo)).Replace("{number:int}", "1003");
            foreach (var visitor in visitors)
            {
                var answer = await visitor.Browser.SendAsync(new HttpMethod(method), url, method == "POST" ? new { } : null, Guid.NewGuid(), 1);
                bool refused = answer.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
                Assert.True(refused != visitor.May.Contains(meantFor), $"{visitor.Name} {address}: {(int)answer.Status} {answer.Text}");
            }
        }
    }

    [Fact]
    public async Task No_address_gives_a_customer_anything_of_another_company()
    {
        await using var world = await World.CreateAsync();
        using var truth = world.Truth();
        var customers = await truth.Users.Where(u => u.CompanyNo != null).Include(u => u.Company).ToListAsync();
        var orders = await truth.Orders.ToListAsync();
        var deliveries = await truth.Deliveries.ToListAsync();
        var requests = await truth.Requests.IgnoreQueryFilters().ToListAsync();
        var totals = orders.ToLookup(o => o.NetTotal);
        int checks = 0;

        foreach (var customer in customers)
        {
            var browser = await world.SignInAsync(customer.Email);

            // Everything that would give another company away: numbers, order references, names, texts, unique amounts.
            var foreign = orders.Where(o => o.CompanyNo != customer.CompanyNo).SelectMany(o => new[] { o.OrderNo, o.PurchaseOrder })
                .Concat(deliveries.Where(d => d.CompanyNo != customer.CompanyNo).Select(d => d.DeliveryNo))
                .Concat(requests.Where(r => r.CompanyNo != customer.CompanyNo).SelectMany(r => new[] { r.Subject, r.Description }))
                .Concat(customers.Where(c => c.CompanyNo != customer.CompanyNo).SelectMany(c => new[] { c.Name, c.Email, c.CompanyNo!, c.Company!.Name }))
                .ToList();

            var urls = new List<string> { "/api/session", "/api/requests" };
            urls.AddRange(new[] { "open", "shipped", "all" }.SelectMany(s => Enumerable.Range(1, 3).Select(p => $"/api/orders?show={s}&page={p}")));
            urls.AddRange(orders.Select(o => $"/api/orders/{o.OrderNo}"));
            urls.AddRange(orders.Select(o => $"/api/orders?show=all&search={Uri.EscapeDataString(o.PurchaseOrder)}"));
            urls.AddRange(orders.Select(o => $"/api/orders?show=all&search={o.OrderNo}"));
            urls.AddRange(requests.Select(r => $"/api/requests/{r.Number}"));
            foreach (string url in urls)
            {
                var answer = await browser.GetAsync(url);
                Assert.DoesNotContain(foreign, f => answer.Text.Contains(f, StringComparison.OrdinalIgnoreCase));
                checks++;
            }

            foreach (var order in orders.Where(o => o.CompanyNo != customer.CompanyNo))
            {
                Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/api/orders/{order.OrderNo}")).Status);
            }

            foreach (var request in requests.Where(r => r.CompanyNo != customer.CompanyNo))
            {
                Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"/api/requests/{request.Number}")).Status);
                Assert.Equal(HttpStatusCode.NotFound, (await browser.ReplyAsync(request.Number, "Let me in")).Status);
            }

            // The reverse, or an empty portal would pass: everything of the own company is there.
            foreach (var order in orders.Where(o => o.CompanyNo == customer.CompanyNo))
            {
                Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync($"/api/orders/{order.OrderNo}")).Status);
            }
        }

        Assert.True(checks > 700, $"only {checks} answers were looked at");
        Assert.Equal(requests.Count, await truth.Requests.CountAsync());
        Assert.False(await truth.RequestEntries.AnyAsync(e => e.Body == "Let me in"));
    }

    [Fact]
    public async Task A_foreign_order_and_an_invented_one_get_the_same_answer()
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        string foreign = world.OrderOf(SampleData.Kelpin);

        Assert.Equal(await anna.GetAsync("/api/orders/99999999"), await anna.GetAsync($"/api/orders/{foreign}"));
        Assert.Equal(await anna.ReportAsync("99999999"), await anna.ReportAsync(foreign));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await anna.ReportAsync(foreign)).Status);
    }

    [Theory]
    [InlineData("companyNo", "10100003")]
    [InlineData("createdById", 5)]
    [InlineData("status", "resolved")]
    [InlineData("assigneeId", 1)]
    [InlineData("number", 1)]
    public async Task A_field_the_form_does_not_have_is_refused(string field, object value)
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        var body = new Dictionary<string, object> { ["category"] = "other", ["subject"] = "Hello", ["description"] = "World", [field] = value };
        Assert.Equal(HttpStatusCode.BadRequest, (await anna.SendAsync(HttpMethod.Post, "/api/requests", body, Guid.NewGuid())).Status);
    }

    [Fact]
    public async Task A_customer_never_learns_of_internal_notes_or_who_was_assigned()
    {
        await using var world = await World.CreateAsync();
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        int number = (await anna.ReportAsync()).Json.GetProperty("number").GetInt32();
        var colleagues = (await ines.GetAsync("/api/support/colleagues")).Json.EnumerateArray().ToList();
        int jonas = colleagues.Single(c => c.GetProperty("name").GetString() == "Jonas Wirth").GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.OK, (await ines.UpdateAsync(number, 1, "new", jonas, "SECRET-NOTE they always complain", @internal: true)).Status);
        Assert.Equal(HttpStatusCode.OK, (await ines.UpdateAsync(number, 2, "new")).Status);
        Assert.Equal(HttpStatusCode.OK, (await ines.UpdateAsync(number, 3, "inProgress", jonas)).Status);

        var seen = await anna.GetAsync($"/api/requests/{number}");
        Assert.DoesNotContain("SECRET-NOTE", seen.Text);
        Assert.DoesNotContain("Jonas", seen.Text);
        var entry = Assert.Single(seen.Json.GetProperty("entries").EnumerateArray());
        Assert.Equal("inProgress", entry.GetProperty("newStatus").GetString());
        Assert.Contains("SECRET-NOTE", (await ines.GetAsync($"/api/support/requests/{number}")).Text);
    }

    [Fact]
    public async Task An_order_that_moves_to_another_company_takes_nothing_along()
    {
        await using var world = await World.CreateAsync();
        var (anna, marco) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Marco));
        string number = world.OrderOf(SampleData.Brennholt, o => world.Erp.DeliveryStatus(o) == "C");
        await anna.ReportAsync(number, "BRENNHOLT-ONLY");
        world.Erp.MoveConfirmedDate(number, 3);
        await world.SyncAsync();
        Assert.NotEqual(0, (await anna.GetAsync($"/api/orders/{number}")).Json.GetProperty("changes").GetArrayLength());

        world.Erp.Edit((orders, _) =>
        {
            var order = orders.Single(o => o.Number == number);
            (order.SoldTo, order.ChangedAt) = (SampleData.Tessalo, DateTimeOffset.UtcNow);
        });
        await world.SyncAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await anna.GetAsync($"/api/orders/{number}")).Status);
        var moved = await marco.GetAsync($"/api/orders/{number}");
        Assert.Equal(HttpStatusCode.OK, moved.Status);
        Assert.Equal(0, moved.Json.GetProperty("changes").GetArrayLength());
        Assert.Equal(0, moved.Json.GetProperty("deliveries").GetArrayLength());
        Assert.DoesNotContain("BRENNHOLT-ONLY", moved.Text);

        // Not even that the old owner has received it already.
        Assert.Equal("confirmed", moved.Json.GetProperty("order").GetProperty("stage").GetString());
        Assert.False(await world.Truth().OrderChanges.AnyAsync(c => c.OrderNo == number));
    }
}
