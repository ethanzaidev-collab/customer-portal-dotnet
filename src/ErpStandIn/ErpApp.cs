using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace ErpStandIn;

/// <summary>What the stand-in does with a request. The portal has to live with every one of them.</summary>
public enum Mode
{
    Normal,

    /// <summary>Answers after 30 seconds.</summary>
    Slow,

    /// <summary>Answers 503 with an OData error.</summary>
    Error,

    /// <summary>Drops the connection without an answer.</summary>
    Down,

    /// <summary>Drops the connection in the middle of the answer.</summary>
    Cut,

    /// <summary>Answers 200 with a web page, as a proxy or a sign-in page in between would.</summary>
    WebPage,
}

/// <summary>Everything a test can turn on the running stand-in.</summary>
public sealed class Controls
{
    public Mode Mode { get; set; } = Mode.Normal;

    /// <summary>The server may return fewer entities than $top asks for.</summary>
    public int MaxPageSize { get; set; } = 1000;

    public TimeSpan SlowBy { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Lets a test change an answer just before it leaves.</summary>
    public Action<JsonObject>? Tamper { get; set; }

    /// <summary>Runs after the data was read and before the answer leaves, to hold an answer back.</summary>
    public Func<string, Task>? BeforeAnswer { get; set; }

    public ConcurrentQueue<string> Requests { get; } = new();
}

public sealed class ErpApp
{
    public const string SalesOrders = "/sap/opu/odata/sap/API_SALES_ORDER_SRV";
    public const string Deliveries = "/sap/opu/odata/sap/API_OUTBOUND_DELIVERY_SRV;v=0002";

    public static async Task Main(string[] args)
    {
        string? path = Environment.GetEnvironmentVariable("ERP_DATA_FILE");
        await Build(args, new ErpStore(path: path), new Controls()).RunAsync();
    }

    public static WebApplication Build(string[] args, ErpStore store, Controls controls)
    {
        var builder = WebApplication.CreateBuilder(args);
        var app = builder.Build();
        string user = app.Configuration["ERP_USER"] ?? "PORTAL_READER";
        string password = app.Configuration["ERP_PASSWORD"] ?? "local-demo-only";
        string expected = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));

        app.UseWhen(context => context.Request.Path.StartsWithSegments("/sap"), sap => sap.Use(async (context, next) =>
        {
            controls.Requests.Enqueue(Uri.UnescapeDataString(context.Request.Path + context.Request.QueryString));
            switch (controls.Mode)
            {
                case Mode.Slow:
                    await Task.Delay(controls.SlowBy, context.RequestAborted);
                    break;
                case Mode.Error:
                    await Error(context, 503, "Service temporarily unavailable");
                    return;
                case Mode.Down:
                    context.Abort();
                    return;
                case Mode.WebPage:
                    context.Response.ContentType = "text/html";
                    await context.Response.WriteAsync("<!doctype html><title>Sign in</title><h1>Sign in to continue</h1>");
                    return;
            }

            if (!AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var given)
                || given.Scheme != "Basic" || given.Parameter != expected)
            {
                context.Response.Headers.WWWAuthenticate = "Basic realm=\"SAP NetWeaver Application Server\"";
                await Error(context, 401, "Unauthorized");
                return;
            }

            try
            {
                await next(context);
            }
            catch (ODataException e)
            {
                await Error(context, 400, e.Message);
            }
        }));

        async Task Answer(HttpContext context, JsonObject body)
        {
            controls.Tamper?.Invoke(body);
            byte[] bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
            if (controls.BeforeAnswer is { } wait)
            {
                await wait(context.Request.Path);
            }

            context.Response.ContentType = "application/json;charset=utf-8";
            context.Response.ContentLength = bytes.Length;
            if (controls.Mode == Mode.Cut)
            {
                await context.Response.Body.WriteAsync(bytes.AsMemory(0, bytes.Length / 2));
                await context.Response.Body.FlushAsync();
                context.Abort();
                return;
            }

            await context.Response.Body.WriteAsync(bytes);
        }

        string Url(HttpContext context, string service) => $"{context.Request.Scheme}://{context.Request.Host}{service}";

        app.MapGet(SalesOrders + "/$metadata", () => Metadata("API_SALES_ORDER_SRV.xml"));
        app.MapGet(Deliveries + "/$metadata", () => Metadata("API_OUTBOUND_DELIVERY_SRV.xml"));

        app.MapGet(SalesOrders + "/A_SalesOrder", context => Answer(context, store.Read((orders, _) =>
            OData.List(orders.Select(o => ODataViews.Of(o, store)), context.Request.Query, Url(context, SalesOrders), "A_SalesOrder", controls.MaxPageSize))));
        app.MapGet(Deliveries + "/A_OutbDeliveryHeader", context => Answer(context, store.Read((_, deliveries) =>
            OData.List(deliveries.Select(ODataViews.Of), context.Request.Query, Url(context, Deliveries), "A_OutbDeliveryHeader", controls.MaxPageSize))));

        app.MapGet(SalesOrders + "/A_SalesOrder('{number}')", async (HttpContext context, string number) =>
        {
            var found = store.Read((orders, _) => orders.Where(o => o.Number == number).Select(o => ODataViews.Of(o, store)).FirstOrDefault());
            await (found is null ? Error(context, 404, "Resource not found")
                : Answer(context, OData.Single(found, context.Request.Query, Url(context, SalesOrders), "A_SalesOrder")));
        });
        app.MapGet(Deliveries + "/A_OutbDeliveryHeader('{number}')", async (HttpContext context, string number) =>
        {
            var found = store.Read((_, deliveries) => deliveries.Where(d => d.Number == number).Select(ODataViews.Of).FirstOrDefault());
            await (found is null ? Error(context, 404, "Resource not found")
                : Answer(context, OData.Single(found, context.Request.Query, Url(context, Deliveries), "A_OutbDeliveryHeader")));
        });

        // Not part of any SAP interface: the switches for the demo. See tools/erp.sh.
        app.MapGet("/stand-in/mode", () => controls.Mode.ToString().ToLowerInvariant());
        app.MapPost("/stand-in/mode/{mode}", (string mode) =>
        {
            if (!Enum.TryParse(mode, ignoreCase: true, out Mode wanted) || !Enum.IsDefined(wanted))
            {
                return Results.BadRequest($"Modes: {string.Join(", ", Enum.GetNames<Mode>()).ToLowerInvariant()}\n");
            }

            controls.Mode = wanted;
            return Results.Text($"The ERP stand-in is now: {wanted.ToString().ToLowerInvariant()}\n");
        });
        app.MapPost("/stand-in/orders/{number}/ship", (string number) => Try(() => $"Shipped with delivery {store.Ship(number)}\n"));
        app.MapPost("/stand-in/orders/{number}/delay/{days:int:range(-365,365)}", (string number, int days) => Try(() =>
        {
            store.MoveConfirmedDate(number, days);
            return $"Confirmed dates of {number} moved by {days} days\n";
        }));
        app.MapPost("/stand-in/orders/{number}/cancel/{item}", (string number, string item) => Try(() =>
        {
            store.CancelItem(number, item);
            return $"Item {item} of {number} cancelled\n";
        }));
        app.MapGet("/health", () => "ok");
        return app;
    }

    private static IResult Try(Func<string> action)
    {
        try
        {
            return Results.Text(action());
        }
        catch (NoSuchDocumentException e)
        {
            return Results.Text(e.Message + "\n", statusCode: 404);
        }
    }

    private static IResult Metadata(string name)
    {
        using var stream = typeof(ErpApp).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return Results.Text(reader.ReadToEnd(), "application/xml");
    }

    private static Task Error(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new JsonObject
        {
            ["error"] = new JsonObject
            {
                ["code"] = $"STANDIN/{status.ToString(CultureInfo.InvariantCulture)}",
                ["message"] = new JsonObject { ["lang"] = "en", ["value"] = message },
            },
        });
    }
}
