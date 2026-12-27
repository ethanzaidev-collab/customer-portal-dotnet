using CustomerPortal.Auth;
using CustomerPortal.Data;
using CustomerPortal.Erp;
using CustomerPortal.Orders;
using CustomerPortal.Requests;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CustomerPortal;

public sealed class PortalApp
{
    public static async Task<int> Main(string[] args)
    {
        if (args is ["migrate", ..])
        {
            return await Migrate.RunAsync();
        }

        await Build(args).RunAsync();
        return 0;
    }

    private static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 64 * 1024);

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<Caller>();
        builder.Services.AddDbContext<PortalDb>((services, db) =>
            db.UseNpgsql(services.GetRequiredService<IConfiguration>().GetConnectionString("Portal")));

        builder.Services.Configure<ErpOptions>(builder.Configuration.GetSection("Erp"));
        builder.Services.AddHttpClient<ErpClient>()
            // A redirect would carry the password to another address.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .AddTypedClient((http, services) => new ErpClient(http, services.GetRequiredService<IOptions<ErpOptions>>().Value));
        builder.Services.AddSingleton<SyncRunner>();
        builder.Services.AddHostedService<SyncWorker>();

        builder.Services.AddScoped<RequestDesk>();
        builder.Services.ConfigureHttpJsonOptions(json => Json.Configure(json.SerializerOptions));
        var keys = builder.Services.AddDataProtection().SetApplicationName("customer-portal");
        if (builder.Configuration["KeyFolder"] is { Length: > 0 } folder)
        {
            keys.PersistKeysToFileSystem(new DirectoryInfo(folder));
        }

        builder.Services.AddPortalSignIn();
        builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);

        var app = builder.Build();
        app.UseExceptionHandler(errors => errors.Run(context =>
            Problem.Is(500, "failed", "Something went wrong on our side. Nothing was saved. Try again in a moment").ExecuteAsync(context)));
        app.UseMiddleware<Protection>();
        app.UseWhen(context => context.Request.Path.StartsWithSegments("/api"), api => api.UseStatusCodePages(pages =>
            Problem.Is(pages.HttpContext.Response.StatusCode, "refused", "The portal could not read this request").ExecuteAsync(pages.HttpContext)));
        app.UseDefaultFiles();
        app.UseStaticFiles();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapSession();
        app.MapOrders();
        app.MapCustomerRequests();
        app.MapSupport();

        app.MapGet("/health", async (PortalDb db, CancellationToken cancel) =>
            await db.Database.CanConnectAsync(cancel) ? Results.Text("ok") : Results.StatusCode(503)).AllowAnonymous();
        app.Map("/api/{**rest}", () => Problem.NotFound("There is no such address")).AllowAnonymous();
        app.MapFallbackToFile("index.html").AllowAnonymous();

        return app;
    }
}
