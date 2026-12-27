using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CustomerPortal.Data;
using CustomerPortal.Erp;
using ErpStandIn;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace CustomerPortal.Tests;

/// <summary>The real time, plus whatever a test adds to it.</summary>
public sealed class TestClock : TimeProvider
{
    private long _offset;
    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _offset));
    public void Advance(TimeSpan by) => Interlocked.Add(ref _offset, by.Ticks);
}

/// <summary>One migrated database, from which every test world gets a copy.</summary>
public static class Template
{
    public const string AppPassword = "tests-only";
    private const string Name = "portal_template";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool _ready;

    /// <summary>The PostgreSQL superuser of the test server, from TEST_DATABASE.</summary>
    public static string Server { get; } = Environment.GetEnvironmentVariable("TEST_DATABASE")
        ?? throw new InvalidOperationException("TEST_DATABASE is not set. Run the tests with ./test.sh");

    public static async Task<string> CopyAsync()
    {
        await Gate.WaitAsync();
        try
        {
            await using var connection = new NpgsqlConnection(Server);
            await connection.OpenAsync();
            if (!_ready)
            {
                await RunAsync(connection, $"DROP DATABASE IF EXISTS {Name} WITH (FORCE)");
                await RunAsync(connection, $"CREATE DATABASE {Name}");
                await Migrate.RunAsync(For(Name) + ";Pooling=false", AppPassword, demo: true);
                _ready = true;
            }

            string copy = "portal_" + Guid.NewGuid().ToString("N")[..12];
            await RunAsync(connection, $"CREATE DATABASE {copy} TEMPLATE {Name}");
            return copy;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task DropAsync(string name)
    {
        await using var connection = new NpgsqlConnection(Server);
        await connection.OpenAsync();
        await RunAsync(connection, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
    }

    public static string For(string database) => new NpgsqlConnectionStringBuilder(Server) { Database = database }.ConnectionString;

    private static async Task RunAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}

/// <summary>
/// The real portal, a real ERP stand-in on a real port and a database of its own. The sync runs when the test says so.
/// </summary>
public sealed class World : IAsyncDisposable
{
    public const string Anna = "anna.reuter@brennholt.example";
    public const string Piet = "piet.lammers@brennholt.example";
    public const string Marco = "marco.vieri@tessalo.example";
    public const string Yuki = "yuki.arata@kelpin.example";
    public const string Ines = "ines.falk@torvane.example";
    public const string Jonas = "jonas.wirth@torvane.example";

    private readonly string _database;
    private readonly WebApplication _erpApp;
    private readonly List<IDisposable> _clients = [];

    public required ErpStore Erp { get; init; }
    public required Controls ErpControls { get; init; }
    public required TestClock Clock { get; init; }
    public required WebApplicationFactory<PortalApp> Portal { get; init; }

    private World(string database, WebApplication erpApp) => (_database, _erpApp) = (database, erpApp);

    public static async Task<World> CreateAsync(bool sync = true, Dictionary<string, string>? settings = null)
    {
        string database = await Template.CopyAsync();
        var (store, controls, clock) = (new ErpStore(), new Controls { SlowBy = TimeSpan.FromSeconds(5) }, new TestClock());
        var erpApp = ErpApp.Build(["--urls", "http://127.0.0.1:0", "--Logging:LogLevel:Default", "Warning"], store, controls);
        await erpApp.StartAsync();

        var portal = new WebApplicationFactory<PortalApp>().WithWebHostBuilder(host =>
        {
            host.UseSetting("ConnectionStrings:Portal", new NpgsqlConnectionStringBuilder(Template.Server)
            {
                Database = database,
                Username = "portal_app",
                Password = Template.AppPassword,
                MaxPoolSize = 40,
            }.ConnectionString);
            host.UseEnvironment("Production");
            host.UseSetting("Demo", "true");
            host.UseSetting("SignIn:TriesPerMinute", "1000");
            host.UseSetting("Erp:BaseUrl", erpApp.Urls.Single());
            host.UseSetting("Erp:User", "PORTAL_READER");
            host.UseSetting("Erp:Password", "local-demo-only");
            host.UseSetting("Erp:SyncEnabled", "false");
            host.UseSetting("Erp:TimeoutSeconds", "0.7");
            host.UseSetting("Logging:LogLevel:Default", "Warning");
            foreach (var (key, value) in settings ?? [])
            {
                host.UseSetting(key, value);
            }

            host.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock)));
        });

        var world = new World(database, erpApp) { Erp = store, ErpControls = controls, Clock = clock, Portal = portal };
        if (sync)
        {
            Assert.True(await world.SyncAsync());
        }

        return world;
    }

    public Task<bool> SyncAsync() => Portal.Services.GetRequiredService<SyncRunner>().RunAsync();

    /// <summary>A browser: it keeps its cookie and sends the header that only the portal's own page can send.</summary>
    public Browser Open()
    {
        var client = Portal.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Portal", "1");
        _clients.Add(client);
        return new Browser(client);
    }

    public async Task<Browser> SignInAsync(string email)
    {
        var browser = Open();
        var answer = await browser.SendAsync(HttpMethod.Post, "/api/session", new { email, password = "demo-only" });
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        return browser;
    }

    /// <summary>
    /// Opens the portal's database connections beforehand. With a cold pool, the first request of a race is done before the others
    /// have a connection, and nothing is tested.
    /// </summary>
    public async Task ReadyForARaceAsync()
    {
        var scopes = Enumerable.Range(0, 40).Select(_ => Portal.Services.CreateAsyncScope()).ToList();
        await Task.WhenAll(scopes.Select(s => s.ServiceProvider.GetRequiredService<PortalDb>().Database.OpenConnectionAsync()));
        foreach (var scope in scopes)
        {
            await scope.DisposeAsync();
        }
    }

    /// <summary>The database as its owner sees it, without any filter.</summary>
    public PortalDb Truth(Caller? caller = null)
    {
        var db = new PortalDb(new DbContextOptionsBuilder<PortalDb>().UseNpgsql(Template.For(_database) + ";Pooling=false").Options, caller ?? Caller.ForSync());
        _clients.Add(db);
        return db;
    }

    /// <summary>A plain connection with the rights of the portal, as if a query had gone around all of its code.</summary>
    public async Task<NpgsqlConnection> RawAsync()
    {
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Template.Server)
        {
            Database = _database,
            Username = "portal_app",
            Password = Template.AppPassword,
            Pooling = false,
        }.ConnectionString);
        _clients.Add(connection);
        await connection.OpenAsync();
        return connection;
    }

    /// <summary>One order of a company, picked by a condition on the ERP's data.</summary>
    public string OrderOf(string company, Func<SalesOrder, bool>? where = null) =>
        Erp.Read((orders, _) => orders.First(o => o.SoldTo == company && (where?.Invoke(o) ?? true)).Number);

    public async ValueTask DisposeAsync()
    {
        _clients.ForEach(c => c.Dispose());
        await Portal.DisposeAsync();
        await _erpApp.StopAsync(new CancellationToken(canceled: true));
        await _erpApp.DisposeAsync();
        await Template.DropAsync(_database);
    }
}

public sealed record Answer(HttpStatusCode Status, string Text)
{
    public JsonElement Json => JsonDocument.Parse(Text).RootElement;
    public string? Code => Json.GetProperty("code").GetString();
}

public sealed class Browser(HttpClient http)
{
    public HttpClient Http { get; } = http;

    public Task<Answer> GetAsync(string url) => SendAsync(HttpMethod.Get, url, null);

    public async Task<Answer> SendAsync(HttpMethod method, string url, object? body, Guid? key = null, int? version = null)
    {
        using var message = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            message.Content = JsonContent.Create(body);
        }

        if (key is { } sendKey)
        {
            message.Headers.Add("Idempotency-Key", sendKey.ToString());
        }

        if (version is { } basedOn)
        {
            message.Headers.TryAddWithoutValidation("If-Match", $"\"{basedOn}\"");
        }

        using var response = await Http.SendAsync(message);
        return new Answer(response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public Task<Answer> ReportAsync(string? orderNo = null, string subject = "Crate damaged", string description = "One corner is open.",
        Guid? key = null, string category = "damaged", string? itemNo = null) =>
        SendAsync(HttpMethod.Post, "/api/requests", new { orderNo, itemNo, category, subject, description }, key ?? Guid.NewGuid());

    public Task<Answer> ReplyAsync(int number, string body, Guid? key = null) =>
        SendAsync(HttpMethod.Post, $"/api/requests/{number}/replies", new { body }, key ?? Guid.NewGuid());

    public Task<Answer> UpdateAsync(int number, int version, string status, int? assigneeId = null, string? text = null, bool @internal = false, Guid? key = null) =>
        SendAsync(HttpMethod.Post, $"/api/support/requests/{number}/updates", new { status, assigneeId, text, @internal }, key ?? Guid.NewGuid(), version);
}
