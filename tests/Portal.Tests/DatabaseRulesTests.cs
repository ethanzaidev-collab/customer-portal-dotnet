using CustomerPortal.Data;
using ErpStandIn;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CustomerPortal.Tests;

/// <summary>
/// There are two locks, the filter in the queries and row level security in PostgreSQL. As long as one holds, nothing shows. So each
/// is tested with the other one taken away.
/// </summary>
public class DatabaseRulesTests
{
    private static readonly string[] OwnRows = ["orders", "order_items", "schedule_lines", "deliveries", "delivery_items", "order_changes", "requests", "request_entries"];

    private static async Task<T> Ask<T>(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private static Task Say(NpgsqlConnection connection, string access, string company = "") =>
        Ask<string>(connection, $"SELECT set_config('app.access', '{access}', false) || set_config('app.company', '{company}', false)");

    private static async Task<World> WithHistoryAsync()
    {
        var world = await World.CreateAsync();
        foreach (string company in new[] { SampleData.Brennholt, SampleData.Tessalo })
        {
            world.Erp.MoveConfirmedDate(world.OrderOf(company, o => o.Items.Any(i => i.Schedule[0].ConfirmedOn is not null)), 2);
        }

        await world.SyncAsync();
        return world;
    }

    [Fact]
    public async Task Without_the_filter_in_the_queries_PostgreSQL_still_shows_only_the_own_rows()
    {
        await using var world = await WithHistoryAsync();
        await using var raw = await world.RawAsync();
        foreach (string table in OwnRows)
        {
            Assert.Equal(0L, await Ask<long>(raw, $"SELECT count(*) FROM {table}")); // nobody said who is asking
        }

        await Say(raw, "None");
        foreach (string table in OwnRows)
        {
            Assert.Equal(0L, await Ask<long>(raw, $"SELECT count(*) FROM {table}"));
        }

        await Say(raw, "Customer", SampleData.Brennholt);
        foreach (string table in new[] { "orders", "deliveries", "order_changes", "requests" })
        {
            Assert.True(await Ask<long>(raw, $"SELECT count(*) FROM {table}") > 0, table);
            Assert.Equal(0L, await Ask<long>(raw, $"SELECT count(*) FROM {table} WHERE company_no <> '{SampleData.Brennholt}'"));
        }

        using var truth = world.Truth();
        var own = truth.Orders.Where(o => o.CompanyNo == SampleData.Brennholt).Select(o => o.OrderNo);
        Assert.Equal(await truth.OrderItems.CountAsync(i => own.Contains(i.OrderNo)), await Ask<long>(raw, "SELECT count(*) FROM order_items"));
        Assert.Equal(await truth.ScheduleLines.CountAsync(i => own.Contains(i.OrderNo)), await Ask<long>(raw, "SELECT count(*) FROM schedule_lines"));
        Assert.Equal(await truth.DeliveryItems.CountAsync(i => own.Contains(i.OrderNo)), await Ask<long>(raw, "SELECT count(*) FROM delivery_items"));
        Assert.True(await Ask<long>(raw, "SELECT count(*) FROM request_entries") > 0);
        Assert.Equal(0L, await Ask<long>(raw, "SELECT count(*) FROM request_entries WHERE kind = 'Note'"));
    }

    [Fact]
    public async Task Without_PostgreSQLs_rules_the_queries_still_show_only_the_own_rows()
    {
        await using var world = await WithHistoryAsync();
        var caller = new Caller();
        using var everything = world.Truth();
        caller.Become(await everything.Users.SingleAsync(u => u.Email == World.Anna));
        using var db = world.Truth(caller); // the owner's connection: row level security does not apply to it

        Assert.True(await db.Orders.AnyAsync() && await db.Deliveries.AnyAsync() && await db.OrderChanges.AnyAsync() && await db.RequestEntries.AnyAsync());
        Assert.False(await db.Orders.AnyAsync(o => o.CompanyNo != SampleData.Brennholt));
        Assert.False(await db.Deliveries.AnyAsync(o => o.CompanyNo != SampleData.Brennholt));
        Assert.False(await db.OrderChanges.AnyAsync(o => o.CompanyNo != SampleData.Brennholt));
        Assert.False(await db.OrderItems.AnyAsync(i => i.Order.CompanyNo != SampleData.Brennholt));
        Assert.False(await db.ScheduleLines.AnyAsync(l => l.Item.Order.CompanyNo != SampleData.Brennholt));
        Assert.False(await db.DeliveryItems.AnyAsync(i => i.Delivery.CompanyNo != SampleData.Brennholt));
        Assert.False(await db.Requests.AnyAsync(r => r.CompanyNo != SampleData.Brennholt));
        Assert.False(await db.RequestEntries.AnyAsync(e => e.Request.CompanyNo != SampleData.Brennholt || e.Kind == EntryKind.Note));

        // A child row cannot be counted past its parent either.
        Assert.Equal(await everything.OrderItems.CountAsync(i => i.Order.CompanyNo == SampleData.Brennholt), await db.OrderItems.CountAsync());
        Assert.Equal(await everything.ScheduleLines.CountAsync(l => l.Item.Order.CompanyNo == SampleData.Brennholt), await db.ScheduleLines.CountAsync());
        Assert.Equal(await everything.DeliveryItems.CountAsync(i => i.Delivery.CompanyNo == SampleData.Brennholt), await db.DeliveryItems.CountAsync());
    }

    [Theory]
    [InlineData("INSERT INTO requests (company_no, category, subject, description, status, created_by_id, created_at, updated_at, version, send_key, fingerprint) VALUES ('10100002', 'Other', 'x', 'x', 'New', 1, now(), now(), 1, gen_random_uuid(), 'x')")]
    [InlineData("UPDATE requests SET company_no = '10100002'")]
    [InlineData("UPDATE requests SET description = 'rewritten'")]
    [InlineData("DELETE FROM requests")]
    [InlineData("UPDATE request_entries SET body = 'rewritten'")]
    [InlineData("DELETE FROM request_entries")]
    [InlineData("INSERT INTO request_entries (request_number, kind, author_id, at, version, send_key) VALUES (1003, 'Message', 1, now(), 9, gen_random_uuid())")]
    [InlineData("INSERT INTO request_entries (request_number, kind, author_id, at, version, send_key) VALUES (1002, 'Note', 1, now(), 9, gen_random_uuid())")]
    [InlineData("INSERT INTO orders SELECT 'X1', company_no, purchase_order, ordered_on, requested_on, currency, net_total, stage, changed_at, read_no FROM orders LIMIT 1")]
    [InlineData("UPDATE users SET role = 'Support', company_no = NULL")]
    [InlineData("ALTER TABLE orders DISABLE ROW LEVEL SECURITY")]
    [InlineData("SET ROLE postgres")]
    public async Task PostgreSQL_refuses_what_a_customer_has_no_business_doing(string sql)
    {
        await using var world = await World.CreateAsync();
        await using var raw = await world.RawAsync();
        await Say(raw, "Customer", SampleData.Brennholt);
        await using var command = new NpgsqlCommand(sql, raw);
        var refused = await Assert.ThrowsAsync<PostgresException>(command.ExecuteNonQueryAsync);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Theory]
    [InlineData("UPDATE orders SET net_total = 0")]
    [InlineData("DELETE FROM orders")]
    [InlineData("UPDATE deliveries SET received_on = now()")]
    [InlineData("UPDATE sync_states SET data_as_of = now()")]
    [InlineData("DELETE FROM order_changes")]
    [InlineData("UPDATE requests SET status = 'Resolved' WHERE number = 1003")]
    public async Task What_PostgreSQL_hides_cannot_be_changed_either(string sql)
    {
        await using var world = await WithHistoryAsync();
        await using var raw = await world.RawAsync();
        await Say(raw, "Customer", SampleData.Brennholt);
        await using var command = new NpgsqlCommand(sql, raw);
        Assert.Equal(0, await command.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Every_table_with_business_data_has_the_rules_switched_on()
    {
        await using var world = await World.CreateAsync(sync: false);
        await using var connection = await world.RawAsync();
        string open = await Ask<string>(connection, """
            SELECT coalesce(string_agg(relname, ', ' ORDER BY relname), '') FROM pg_class
            WHERE relkind = 'r' AND relnamespace = 'public'::regnamespace AND NOT relrowsecurity
            """);
        Assert.Equal("__EFMigrationsHistory, companies, users", open);
    }

    [Fact]
    public async Task A_pooled_connection_does_not_remember_the_last_visitor()
    {
        await using var world = await World.CreateAsync();
        var (anna, marco) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Marco));
        await Task.WhenAll(Enumerable.Range(0, 120).Select(async i =>
        {
            var (browser, own) = i % 2 == 0 ? (anna, "BM-26-") : (marco, "PO/TES/");
            var orders = (await browser.GetAsync("/api/orders?show=all")).Json.GetProperty("orders").EnumerateArray().ToList();
            Assert.NotEmpty(orders);
            Assert.All(orders, o => Assert.StartsWith(own, o.GetProperty("purchaseOrder").GetString()));
        }));
    }
}
