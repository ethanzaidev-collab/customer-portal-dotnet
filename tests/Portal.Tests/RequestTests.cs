using System.Net;
using CustomerPortal.Data;
using ErpStandIn;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Tests;

/// <summary>Acceptance: a repeated send creates one request, and nobody overwrites a change they have not seen.</summary>
public class RequestTests
{
    private static int Number(Answer answer) => answer.Json.GetProperty("number").GetInt32();
    private static bool Already(Answer answer) => answer.Json.GetProperty("alreadyReported").GetBoolean();

    // ---- one problem, one request ----

    [Fact]
    public async Task The_same_send_again_gives_the_same_request()
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        var key = Guid.NewGuid();
        var first = await anna.ReportAsync(key: key);
        var second = await anna.ReportAsync(key: key);

        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (first.Status, second.Status));
        Assert.Equal(Number(first), Number(second));
        Assert.False(Already(second)); // for the customer, it simply worked
        Assert.Equal(1, await world.Truth().Requests.CountAsync(r => r.Subject == "Crate damaged"));
    }

    [Fact]
    public async Task Forty_sends_at_the_same_moment_give_one_request()
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        var key = Guid.NewGuid();
        await world.ReadyForARaceAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => anna.ReportAsync(key: key)));

        Assert.Single(answers, a => a.Status == HttpStatusCode.Created);
        Assert.All(answers, a => Assert.True(a.Status is HttpStatusCode.Created or HttpStatusCode.OK, a.Text));
        Assert.Single(answers.Select(Number).Distinct());
        Assert.Equal(1, await world.Truth().Requests.CountAsync(r => r.Subject == "Crate damaged"));
    }

    [Fact]
    public async Task The_same_problem_typed_in_again_leads_to_the_open_request()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, piet) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Piet));
        var first = await anna.ReportAsync();
        var again = await anna.ReportAsync(subject: "  crate   DAMAGED ");
        var colleague = await piet.ReportAsync();

        Assert.True(Already(again) && Already(colleague));
        Assert.Equal([Number(first), Number(first)], new[] { Number(again), Number(colleague) });
        Assert.Equal(1, await world.Truth().Requests.CountAsync(r => r.Subject == "Crate damaged"));
    }

    [Fact]
    public async Task The_same_problem_from_twenty_open_forms_at_once_gives_one_request()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, piet) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Piet));
        await world.ReadyForARaceAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => (i % 2 == 0 ? anna : piet).ReportAsync()));
        Assert.Single(answers, a => a.Status == HttpStatusCode.Created);
        Assert.Single(answers.Select(Number).Distinct());
        Assert.Equal(1, await world.Truth().Requests.CountAsync(r => r.Subject == "Crate damaged"));
    }

    [Fact]
    public async Task Another_order_another_text_or_another_company_is_another_problem()
    {
        await using var world = await World.CreateAsync();
        var (anna, marco) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Marco));
        string order = world.OrderOf(SampleData.Brennholt);
        var answers = new[]
        {
            await anna.ReportAsync(), await anna.ReportAsync(order), await anna.ReportAsync(order, itemNo: "10"), await anna.ReportAsync(order, itemNo: "20"),
            await anna.ReportAsync(description: "Two corners are open."), await anna.ReportAsync(category: "other"), await marco.ReportAsync(),
        };
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.Created, a.Status));
        Assert.Equal(answers.Length, answers.Select(Number).Distinct().Count());
    }

    [Fact]
    public async Task After_it_was_resolved_the_same_problem_is_a_new_one_but_the_old_send_is_not()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        var key = Guid.NewGuid();
        int first = Number(await anna.ReportAsync(key: key));
        Assert.Equal(HttpStatusCode.OK, (await ines.UpdateAsync(first, 1, "resolved", text: "A new crate is on its way.")).Status);

        Assert.Equal(first, Number(await anna.ReportAsync(key: key))); // a very late repeat
        var next = await anna.ReportAsync();
        Assert.Equal(HttpStatusCode.Created, next.Status);
        Assert.NotEqual(first, Number(next));

        // Opening the old one again must not run into the new one.
        Assert.Equal(HttpStatusCode.NoContent, (await anna.ReplyAsync(first, "The new crate is damaged as well.")).Status);
    }

    [Fact]
    public async Task One_key_for_two_different_problems_is_refused()
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        var key = Guid.NewGuid();
        await anna.ReportAsync(key: key);
        var other = await anna.ReportAsync(subject: "Something else", key: key);
        Assert.Equal((HttpStatusCode.Conflict, "key_reused"), (other.Status, other.Code));
        Assert.False(await world.Truth().Requests.AnyAsync(r => r.Subject == "Something else"));
    }

    [Fact]
    public async Task One_key_for_different_problems_at_the_same_moment_still_gives_one_request()
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        await world.ReadyForARaceAsync();
        for (int round = 1; round <= 5; round++)
        {
            var key = Guid.NewGuid();
            var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => anna.ReportAsync(subject: $"Problem {round}.{i}", key: key)));
            Assert.Single(answers, a => a.Status == HttpStatusCode.Created);
            Assert.Equal(19, answers.Count(a => a.Status == HttpStatusCode.Conflict && a.Code == "key_reused"));
            Assert.Equal(round, await world.Truth().Requests.CountAsync(r => r.Subject.StartsWith("Problem ")));
        }
    }

    [Fact]
    public async Task The_database_itself_refuses_a_second_entry_with_the_same_key()
    {
        await using var world = await World.CreateAsync(sync: false);
        await using var raw = await world.RawAsync();
        await using var command = new Npgsql.NpgsqlCommand("""
            SELECT set_config('app.access', 'Support', false);
            INSERT INTO request_entries (request_number, kind, author_id, at, version, send_key)
            SELECT request_number, kind, author_id, at, version, send_key FROM request_entries LIMIT 1
            """, raw);
        var refused = await Assert.ThrowsAsync<Npgsql.PostgresException>(command.ExecuteNonQueryAsync);
        Assert.Equal(PortalDb.SameEntry, refused.ConstraintName);
    }

    [Fact]
    public async Task A_key_only_counts_for_the_person_who_used_it()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, marco) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Marco));
        var key = Guid.NewGuid();
        int hers = Number(await anna.ReportAsync(key: key));
        var his = await marco.ReportAsync(key: key);
        Assert.Equal(HttpStatusCode.Created, his.Status);
        Assert.NotEqual(hers, Number(his));
    }

    [Theory]
    [InlineData("category", "", "Title", "Text")]
    [InlineData("subject", "other", "  ", "Text")]
    [InlineData("subject", "other", "TOO-LONG", "Text")]
    [InlineData("description", "other", "Title", " \n ")]
    [InlineData("description", "other", "Title", "TOO-LONG")]
    public async Task An_incomplete_form_names_the_field(string field, string category, string subject, string description)
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        var answer = await anna.SendAsync(HttpMethod.Post, "/api/requests", new
        {
            category = category == "" ? null : category,
            subject = subject == "TOO-LONG" ? new string('x', 121) : subject,
            description = description == "TOO-LONG" ? new string('x', 4001) : description,
        }, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, answer.Status);
        Assert.Equal(field, answer.Json.GetProperty("field").GetString());
    }

    [Fact]
    public async Task An_item_must_belong_to_the_order()
    {
        await using var world = await World.CreateAsync();
        var anna = await world.SignInAsync(World.Anna);
        var wrong = await anna.ReportAsync(world.OrderOf(SampleData.Brennholt), itemNo: "990");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "itemNo"), (wrong.Status, wrong.Json.GetProperty("field").GetString()));
        var alone = await anna.ReportAsync(null, itemNo: "10");
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "orderNo"), (alone.Status, alone.Json.GetProperty("field").GetString()));
    }

    // ---- replies ----

    [Fact]
    public async Task A_repeated_reply_appears_once()
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        int number = Number(await anna.ReportAsync());
        var key = Guid.NewGuid();
        await world.ReadyForARaceAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 15).Select(_ => anna.ReplyAsync(number, "Any news?", key)));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a.Status));
        Assert.Equal(1, await world.Truth().RequestEntries.IgnoreQueryFilters().CountAsync(e => e.RequestNumber == number));
        Assert.Equal(HttpStatusCode.Conflict, (await anna.ReplyAsync(number, "Another text", key)).Status);
    }

    [Fact]
    public async Task Replies_written_at_the_same_time_all_arrive()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, piet) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Piet));
        int number = Number(await anna.ReportAsync());
        await world.ReadyForARaceAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => (i % 2 == 0 ? anna : piet).ReplyAsync(number, $"Reply {i}")));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a.Status));
        var entries = await world.Truth().RequestEntries.IgnoreQueryFilters().Where(e => e.RequestNumber == number).ToListAsync();
        Assert.Equal(Enumerable.Range(0, 10).Select(i => $"Reply {i}"), entries.Select(e => e.Body).Order());
        Assert.Equal(Enumerable.Range(2, 10), entries.Select(e => e.Version).Order());
    }

    [Theory]
    [InlineData("waiting", null, "inProgress")]
    [InlineData("resolved", "Done.", "inProgress")]
    [InlineData("inProgress", null, "inProgress")]
    public async Task A_reply_puts_a_waiting_or_resolved_request_back_to_work(string status, string? text, string after)
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        int number = Number(await anna.ReportAsync());
        await ines.UpdateAsync(number, 1, status, text: text);
        await anna.ReplyAsync(number, "Here is what you asked for.");
        Assert.Equal(after, (await anna.GetAsync($"/api/requests/{number}")).Json.GetProperty("status").GetString());
    }

    // ---- two people, one request ----

    [Fact]
    public async Task Whoever_saves_second_is_told_and_nothing_is_overwritten()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines, jonas) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines), await world.SignInAsync(World.Jonas));
        int number = Number(await anna.ReportAsync());

        Assert.Equal(HttpStatusCode.OK, (await ines.UpdateAsync(number, 1, "waiting", text: "Which corner is it?")).Status);
        var second = await jonas.UpdateAsync(number, 1, "resolved", text: "Closed, nothing to do.");

        Assert.Equal((HttpStatusCode.PreconditionFailed, "changed_meanwhile"), (second.Status, second.Code));
        var current = second.Json.GetProperty("current");
        Assert.Equal(("waiting", 2), (current.GetProperty("status").GetString(), current.GetProperty("version").GetInt32()));
        Assert.Equal("Ines Falk", current.GetProperty("entries")[0].GetProperty("author").GetString());
        Assert.DoesNotContain("nothing to do", (await anna.GetAsync($"/api/requests/{number}")).Text);

        // With the new state in view, it goes through.
        Assert.Equal(HttpStatusCode.OK, (await jonas.UpdateAsync(number, 2, "resolved", text: "Closed, nothing to do.")).Status);
    }

    [Fact]
    public async Task Of_twenty_changes_at_the_same_moment_one_is_saved_and_nineteen_are_told()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines, jonas) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines), await world.SignInAsync(World.Jonas));
        int number = Number(await anna.ReportAsync());
        await world.ReadyForARaceAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => (i % 2 == 0 ? ines : jonas).UpdateAsync(number, 1, "inProgress", text: $"Text {i}")));

        Assert.Single(answers, a => a.Status == HttpStatusCode.OK);
        Assert.Equal(19, answers.Count(a => a.Status == HttpStatusCode.PreconditionFailed));
        using var truth = world.Truth();
        Assert.Equal(1, await truth.RequestEntries.IgnoreQueryFilters().CountAsync(e => e.RequestNumber == number));
        Assert.Equal(2, (await truth.Requests.SingleAsync(r => r.Number == number)).Version);
    }

    [Fact]
    public async Task A_reply_of_the_customer_also_counts_as_a_change()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        int number = Number(await anna.ReportAsync());
        await anna.ReplyAsync(number, "It got worse.");
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await ines.UpdateAsync(number, 1, "resolved", text: "All fine.")).Status);
    }

    [Fact]
    public async Task A_repeated_save_is_not_mistaken_for_somebody_elses_change()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines, jonas) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines), await world.SignInAsync(World.Jonas));
        int number = Number(await anna.ReportAsync());
        var key = Guid.NewGuid();
        await world.ReadyForARaceAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ines.UpdateAsync(number, 1, "inProgress", text: "Looking into it.", key: key)));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.Status));
        await jonas.UpdateAsync(number, 2, "waiting");

        var late = await ines.UpdateAsync(number, 1, "inProgress", text: "Looking into it.", key: key);
        Assert.Equal((HttpStatusCode.OK, "waiting"), (late.Status, late.Json.GetProperty("status").GetString()));
        Assert.Equal(1, await world.Truth().RequestEntries.IgnoreQueryFilters().CountAsync(e => e.RequestNumber == number && e.Body == "Looking into it."));
        Assert.Equal(HttpStatusCode.Conflict, (await ines.UpdateAsync(number, 3, "inProgress", text: "Another text", key: key)).Status);
    }

    [Fact]
    public async Task A_change_must_say_what_it_is_based_on()
    {
        await using var world = await World.CreateAsync(sync: false);
        var ines = await world.SignInAsync(World.Ines);
        var answer = await ines.SendAsync(HttpMethod.Post, "/api/support/requests/1002/updates", new { status = "inProgress" }, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.PreconditionRequired, answer.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await ines.SendAsync(HttpMethod.Post, "/api/support/requests/1002/updates", new { status = "inProgress" }, version: 4)).Status);
    }

    // ---- rules for support ----

    [Fact]
    public async Task Resolving_needs_an_answer_the_customer_can_read()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        int number = Number(await anna.ReportAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ines.UpdateAsync(number, 1, "resolved")).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ines.UpdateAsync(number, 1, "resolved", text: "Only for us", @internal: true)).Status);
        Assert.Equal(HttpStatusCode.OK, (await ines.UpdateAsync(number, 1, "resolved", text: "A new crate is on its way.")).Status);
    }

    [Fact]
    public async Task A_request_cannot_become_new_again_go_to_a_customer_or_be_saved_unchanged()
    {
        await using var world = await World.CreateAsync(sync: false);
        var (anna, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Ines));
        int number = Number(await anna.ReportAsync());
        int annasId = (await world.Truth().Users.SingleAsync(u => u.Email == World.Anna)).Id;

        Assert.Equal("text", (await ines.UpdateAsync(number, 1, "new")).Json.GetProperty("field").GetString());
        Assert.Equal("assigneeId", (await ines.UpdateAsync(number, 1, "inProgress", annasId)).Json.GetProperty("field").GetString());
        await ines.UpdateAsync(number, 1, "inProgress");
        Assert.Equal("status", (await ines.UpdateAsync(number, 2, "new")).Json.GetProperty("field").GetString());
    }

    [Fact]
    public async Task The_queue_filters_and_puts_the_longest_wait_first()
    {
        await using var world = await World.CreateAsync(sync: false);
        var ines = await world.SignInAsync(World.Ines);
        async Task<string> Queue(string query) => string.Join(" ", (await ines.GetAsync("/api/support/requests" + query)).Json.EnumerateArray().Select(r => r.GetProperty("number").GetInt32()));
        Assert.Equal("1002 1004 1005 1003", await Queue(""));
        Assert.Equal("1002", await Queue("?whose=mine"));
        Assert.Equal("1004 1005", await Queue("?whose=nobody"));
        Assert.Equal("1003", await Queue("?status=inProgress"));
        Assert.Equal("1001", await Queue("?status=resolved"));
        Assert.Equal(5, (await Queue("?resolved=true")).Split(' ').Length);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await ines.GetAsync("/api/support/requests?status=7")).Status);
    }
}
