using CustomerPortal.Auth;
using CustomerPortal.Data;
using CustomerPortal.Erp;
using CustomerPortal.Orders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CustomerPortal.Requests;

public sealed record Colleague(int Id, string Name, bool Me);

public enum Whose { Everyone, Mine, Nobody }

public sealed record ErpProblem(DocumentKind Kind, string DocumentNo, string Message, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);

public sealed record ErpStatus(Freshness Freshness, DateTimeOffset? LastAttemptAt, DateTimeOffset? LastFullPassAt, string? LastError,
    DateTimeOffset? FailingSince, double SyncEverySeconds, int Orders, int Deliveries, IReadOnlyList<ErpProblem> Problems);

public static class RequestEndpoints
{
    public static void MapCustomerRequests(this IEndpointRouteBuilder routes)
    {
        var requests = routes.MapGroup("/api/requests").RequireAuthorization(Policies.Customer);
        requests.MapGet("", async (PortalDb db, CancellationToken cancel) => Results.Json(await RequestViews.ListForCustomerAsync(db, cancel)));
        requests.MapGet("{number:int}", async (int number, PortalDb db, CancellationToken cancel) =>
            await RequestViews.ForCustomerAsync(db, number, cancel) is { } view ? Results.Json(view)
                : Problem.NotFound("There is no such request in your account"));
        requests.MapPost("", (NewRequest form, HttpRequest http, RequestDesk desk, CancellationToken cancel) =>
            http.TryGetSendKey(out var key) ? desk.CreateAsync(form, key, cancel) : Task.FromResult(HttpRequestExtensions.NoSendKey));
        requests.MapPost("{number:int}/replies", (int number, NewReply form, HttpRequest http, RequestDesk desk, CancellationToken cancel) =>
            http.TryGetSendKey(out var key) ? desk.ReplyAsync(number, form, key, cancel) : Task.FromResult(HttpRequestExtensions.NoSendKey));
    }

    public static void MapSupport(this IEndpointRouteBuilder routes)
    {
        var support = routes.MapGroup("/api/support").RequireAuthorization(Policies.Support);
        support.MapGet("requests", ListAsync);
        support.MapGet("requests/{number:int}", async (int number, PortalDb db, CancellationToken cancel) =>
            await RequestViews.ForSupportAsync(db, number, cancel) is { } view ? Results.Json(view) : Problem.NotFound("There is no such request"));
        support.MapPost("requests/{number:int}/updates", UpdateAsync);
        support.MapGet("colleagues", async (Caller caller, PortalDb db, CancellationToken cancel) => Results.Json(
            await db.Users.Where(u => u.Role == UserRole.Support && u.Active).OrderBy(u => u.Name)
                .Select(u => new Colleague(u.Id, u.Name, u.Id == caller.UserId)).ToListAsync(cancel)));
        support.MapGet("erp", ErpAsync);
    }

    private static async Task<IResult> ListAsync(PortalDb db, Caller caller, CancellationToken cancel, string? status = null,
        string? whose = null, bool resolved = false)
    {
        if (!Query.TryRead<RequestStatus?>(status, null, out var wantedStatus) || !Query.TryRead(whose, Whose.Everyone, out var owner))
        {
            return Problem.Invalid("status", "There is no such filter");
        }

        var requests = db.Requests.AsNoTracking();
        requests = wantedStatus is { } wanted ? requests.Where(r => r.Status == wanted)
            : resolved ? requests : requests.Where(r => r.Status != RequestStatus.Resolved);
        requests = owner switch
        {
            Whose.Mine => requests.Where(r => r.AssigneeId == caller.UserId),
            Whose.Nobody => requests.Where(r => r.AssigneeId == null),
            _ => requests,
        };

        // Whoever has waited longest comes first.
        return Results.Json(await requests.OrderBy(r => r.UpdatedAt).ThenBy(r => r.Number).Take(200)
            .Select(r => new SupportRequestRow(r.Number, r.Company.Name, r.Subject, r.Category, r.OrderNo, r.Status, r.Assignee!.Name,
                r.CreatedAt, r.UpdatedAt)).ToListAsync(cancel));
    }

    private static Task<IResult> UpdateAsync(int number, RequestUpdate form, HttpRequest http, RequestDesk desk, CancellationToken cancel)
    {
        if (!http.TryGetSendKey(out var key))
        {
            return Task.FromResult(HttpRequestExtensions.NoSendKey);
        }

        // Without it, the portal could not tell whether the change was made with the current state in view.
        return int.TryParse(http.Headers.IfMatch.ToString().Trim('"'), out int version)
            ? desk.UpdateAsync(number, form, version, key, cancel)
            : Task.FromResult(Problem.Is(428, "no_version", "The If-Match header must name the version this change is based on"));
    }

    private static async Task<IResult> ErpAsync(PortalDb db, TimeProvider clock, IOptions<ErpOptions> erp, CancellationToken cancel)
    {
        var state = await db.SyncStates.AsNoTracking().SingleAsync(cancel);
        var problems = await db.SyncProblems.AsNoTracking().OrderBy(p => p.FirstSeenAt)
            .Select(p => new ErpProblem(p.Kind, p.DocumentNo, p.Message, p.FirstSeenAt, p.LastSeenAt)).ToListAsync(cancel);
        return Results.Json(new ErpStatus(await OrderEndpoints.FreshnessAsync(db, clock, erp.Value, cancel), state.LastAttemptAt, state.LastFullPassAt,
            state.LastError, state.FailingSince, erp.Value.SyncEverySeconds, await db.Orders.CountAsync(cancel), await db.Deliveries.CountAsync(cancel), problems));
    }
}
