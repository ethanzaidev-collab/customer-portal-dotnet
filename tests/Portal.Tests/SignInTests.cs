using System.Net;
using System.Net.Http.Json;
using CustomerPortal.Data;
using ErpStandIn;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Tests;

public class SignInTests
{
    private static Task<Answer> Try(Browser browser, string email, string password) =>
        browser.SendAsync(HttpMethod.Post, "/api/session", new { email, password });

    [Fact]
    public async Task A_wrong_password_and_an_unknown_account_look_the_same()
    {
        await using var world = await World.CreateAsync(sync: false);
        var wrong = await Try(world.Open(), World.Anna, "wrong");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.Status);
        Assert.Equal(wrong, await Try(world.Open(), "nobody@brennholt.example", "wrong"));
        Assert.Equal(HttpStatusCode.OK, (await Try(world.Open(), " Anna.Reuter@Brennholt.example ", "demo-only")).Status);
    }

    [Fact]
    public async Task Guessing_is_slowed_down_per_account()
    {
        await using var world = await World.CreateAsync(sync: false, settings: new() { ["SignIn:TriesPerMinute"] = "5" });
        var browser = world.Open();
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Try(browser, World.Anna, "guess" + i)).Status);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Try(browser, World.Anna.ToUpperInvariant(), "demo-only")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Try(browser, World.Marco, "demo-only")).Status);
    }

    [Fact]
    public async Task A_locked_or_moved_account_loses_its_old_access_with_the_next_click()
    {
        await using var world = await World.CreateAsync();
        var (anna, piet, ines) = (await world.SignInAsync(World.Anna), await world.SignInAsync(World.Piet), await world.SignInAsync(World.Ines));
        string brennholts = world.OrderOf(SampleData.Brennholt);
        using var truth = world.Truth();
        await truth.Users.Where(u => u.Email == World.Anna).ExecuteUpdateAsync(u => u.SetProperty(x => x.Active, false));
        await truth.Users.Where(u => u.Email == World.Piet).ExecuteUpdateAsync(u => u.SetProperty(x => x.CompanyNo, SampleData.Tessalo));
        await truth.Users.Where(u => u.Email == World.Ines).ExecuteUpdateAsync(u => u.SetProperty(x => x.Role, UserRole.Customer).SetProperty(x => x.CompanyNo, SampleData.Tessalo));

        Assert.Equal(HttpStatusCode.Unauthorized, (await anna.GetAsync("/api/orders")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await piet.GetAsync($"/api/orders/{brennholts}")).Status);
        Assert.Equal(HttpStatusCode.OK, (await piet.GetAsync($"/api/orders/{world.OrderOf(SampleData.Tessalo)}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await ines.GetAsync("/api/support/requests")).Status);
    }

    [Fact]
    public async Task Signing_out_ends_the_session_and_the_cookie_is_out_of_reach_for_scripts_and_other_sites()
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = world.Open();
        using var answer = await anna.Http.PostAsJsonAsync("/api/session", new { email = World.Anna, password = "demo-only" });
        string cookie = Assert.Single(answer.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Equal(HttpStatusCode.NoContent, (await anna.SendAsync(HttpMethod.Delete, "/api/session", null)).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anna.GetAsync("/api/orders")).Status);
    }

    [Theory]
    [InlineData("POST", "/api/requests")]
    [InlineData("POST", "/api/requests/1002/replies")]
    [InlineData("DELETE", "/api/session")]
    public async Task A_change_without_the_portals_own_header_is_refused(string method, string url)
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        anna.Http.DefaultRequestHeaders.Remove("X-Portal");
        var answer = await anna.SendAsync(new HttpMethod(method), url, method == "POST" ? new { body = "x" } : null, Guid.NewGuid());
        Assert.Equal((HttpStatusCode.BadRequest, "foreign_request"), (answer.Status, answer.Code));
    }

    [Fact]
    public async Task The_demo_accounts_are_only_shown_in_the_demo()
    {
        await using var demo = await World.CreateAsync(sync: false);
        await using var real = await World.CreateAsync(sync: false, settings: new() { ["Demo"] = "false" });
        Assert.Equal(7, (await demo.Open().GetAsync("/api/demo-accounts")).Json.GetArrayLength());
        Assert.Equal(0, (await real.Open().GetAsync("/api/demo-accounts")).Json.GetArrayLength());
    }

    [Fact]
    public async Task Nonsense_gets_a_readable_refusal_and_never_a_stack_trace()
    {
        await using var world = await World.CreateAsync(sync: false);
        var anna = await world.SignInAsync(World.Anna);
        using var broken = new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json");
        broken.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        using var message = new HttpRequestMessage(HttpMethod.Post, "/api/requests") { Content = broken };
        using var answer = await anna.Http.SendAsync(message);
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("could not read", await answer.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await anna.GetAsync("/api/orders/%27%3B--")).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await anna.GetAsync("/api/orders?show=1")).Status);
        Assert.Equal(HttpStatusCode.OK, (await anna.GetAsync("/api/orders?page=-5&search=%25'%3B--%5C_")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await anna.GetAsync("/api/nothing/here")).Status);
    }
}
