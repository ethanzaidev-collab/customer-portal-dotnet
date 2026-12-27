using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CustomerPortal.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CustomerPortal.Requests;

public sealed record NewRequest(string? OrderNo, string? ItemNo, RequestCategory? Category, string? Subject, string? Description);

public sealed record NewReply(string? Body);

/// <summary>The form as support saw it: the whole state, plus a text if there is one.</summary>
public sealed record RequestUpdate(RequestStatus? Status, int? AssigneeId, string? Text, bool Internal);

/// <param name="AlreadyReported">The same problem was open already. Nothing new was created.</param>
public sealed record Created(int Number, bool AlreadyReported);

public sealed record Conflict(string Code, string Message, SupportRequestView Current);

/// <summary>
/// Everything that changes a request. Three rules live here: the same send counts once, the same open problem exists once,
/// and nobody overwrites a change they have not seen.
/// </summary>
public sealed partial class RequestDesk(PortalDb db, Caller caller, TimeProvider clock)
{
    private const int SubjectLimit = 120;
    private const int TextLimit = 4000;

    public async Task<IResult> CreateAsync(NewRequest form, Guid sendKey, CancellationToken cancel)
    {
        string subject = Clean(form.Subject), description = Clean(form.Description);
        string? orderNo = NullIfEmpty(form.OrderNo), itemNo = NullIfEmpty(form.ItemNo);
        if (form.Category is not { } category)
        {
            return Problem.Invalid("category", "Choose what kind of problem it is");
        }

        if (subject.Length is 0 or > SubjectLimit)
        {
            return Problem.Invalid("subject", $"Give the problem a title of up to {SubjectLimit} characters");
        }

        if (description.Length is 0 or > TextLimit)
        {
            return Problem.Invalid("description", $"Describe the problem in up to {TextLimit:N0} characters");
        }

        string fingerprint = Fingerprint(caller.CompanyNo!, orderNo, itemNo, category.ToString(), subject, description);
        if (await SentBeforeAsync(sendKey, fingerprint, cancel) is { } before)
        {
            return before;
        }

        if (itemNo is not null && orderNo is null)
        {
            return Problem.Invalid("orderNo", "Choose the order this item belongs to");
        }

        if (orderNo is not null)
        {
            // Goes through the caller's own view of the orders, so another company's order is as unknown as an invented one.
            var items = await db.Orders.Where(o => o.OrderNo == orderNo).Select(o => o.Items.Select(i => i.ItemNo).ToList()).FirstOrDefaultAsync(cancel);
            if (items is null)
            {
                return Problem.Invalid("orderNo", "There is no such order in your account");
            }

            if (itemNo is not null && !items.Contains(itemNo))
            {
                return Problem.Invalid("itemNo", $"Order {orderNo} has no item {itemNo}");
            }
        }

        var now = clock.GetUtcNow();
        var request = new Request
        {
            CompanyNo = caller.CompanyNo!,
            OrderNo = orderNo,
            ItemNo = itemNo,
            Category = category,
            Subject = subject,
            Description = description,
            CreatedById = caller.UserId,
            CreatedAt = now,
            UpdatedAt = now,
            SendKey = sendKey,
            Fingerprint = fingerprint,
            OpenFingerprint = fingerprint,
        };
        db.Requests.Add(request);
        try
        {
            await db.SaveChangesAsync(cancel);
            return Results.Json(new Created(request.Number, AlreadyReported: false), statusCode: 201);
        }
        catch (DbUpdateException e) when (Violates(e, PortalDb.SameSend, PortalDb.SameProblem))
        {
            // Two sends at the same moment: both looked, neither found anything, and the database let one through.
            db.ChangeTracker.Clear();
        }

        if (await SentBeforeAsync(sendKey, fingerprint, cancel) is { } winner)
        {
            return winner;
        }

        int same = await db.Requests.Where(r => r.OpenFingerprint == fingerprint).Select(r => r.Number).FirstOrDefaultAsync(cancel);
        return same != 0
            ? Results.Json(new Created(same, AlreadyReported: true))
            : Problem.Is(409, "try_again", "The same problem was closed at this moment. Send it again if it is still there");
    }

    private async Task<IResult?> SentBeforeAsync(Guid sendKey, string fingerprint, CancellationToken cancel)
    {
        var before = await db.Requests.Where(r => r.CreatedById == caller.UserId && r.SendKey == sendKey)
            .Select(r => new { r.Number, r.Fingerprint }).FirstOrDefaultAsync(cancel);
        return before is null ? null
            : before.Fingerprint == fingerprint ? Results.Json(new Created(before.Number, AlreadyReported: false))
            : Problem.Is(409, "key_reused", $"This form was already sent as request {before.Number}. Open a new form for another problem");
    }

    public async Task<IResult> ReplyAsync(int number, NewReply form, Guid sendKey, CancellationToken cancel)
    {
        string body = Clean(form.Body);
        if (body.Length is 0 or > TextLimit)
        {
            return Problem.Invalid("body", $"Write a reply of up to {TextLimit:N0} characters");
        }

        // A reply only adds something, so there is nothing to ask the customer: on a clash, look again and add it to that.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            db.ChangeTracker.Clear();
            var request = await db.Requests.FirstOrDefaultAsync(r => r.Number == number, cancel);
            if (request is null)
            {
                return Problem.NotFound("There is no such request in your account");
            }

            var before = await EntryAsync(number, sendKey, cancel);
            if (before is not null)
            {
                return before.Body == body ? Results.NoContent()
                    : Problem.Is(409, "key_reused", "This reply was already sent with another text. Reload the page to see it");
            }

            var old = request.Status;
            if (old is RequestStatus.Waiting or RequestStatus.Resolved)
            {
                request.Status = RequestStatus.InProgress;
            }

            Add(request, EntryKind.Message, body, old, null, null, sendKey);
            if (await TrySaveAsync(cancel))
            {
                return Results.NoContent();
            }
        }

        return Problem.Is(503, "busy", "This request is being changed by many people at once. Send your reply again");
    }

    public async Task<IResult> UpdateAsync(int number, RequestUpdate form, int basedOn, Guid sendKey, CancellationToken cancel)
    {
        var request = await db.Requests.Include(r => r.Assignee).FirstOrDefaultAsync(r => r.Number == number, cancel);
        if (request is null)
        {
            return Problem.NotFound("There is no such request");
        }

        string text = Clean(form.Text);
        var before = await EntryAsync(number, sendKey, cancel);
        if (before is not null)
        {
            // The answer to the first send got lost. It did its work, and must not be mistaken for somebody else's change.
            return (before.Body ?? "") == text ? Results.Json(await RequestViews.ForSupportAsync(db, number, cancel))
                : Problem.Is(409, "key_reused", "This was already saved with another text. Reload the page to see it");
        }

        if (request.Version != basedOn)
        {
            return await ConflictAsync(number, cancel);
        }

        if (form.Status is not { } status)
        {
            return Problem.Invalid("status", "Choose a status");
        }

        if (text.Length > TextLimit)
        {
            return Problem.Invalid("text", $"Keep the text to {TextLimit:N0} characters");
        }

        if (status == RequestStatus.New && request.Status != RequestStatus.New)
        {
            return Problem.Invalid("status", "A request that was worked on cannot become new again");
        }

        if (status == RequestStatus.Resolved && request.Status != RequestStatus.Resolved && (text == "" || form.Internal))
        {
            return Problem.Invalid("text", "Tell the customer how it was resolved");
        }

        User? assignee = null;
        if (form.AssigneeId is { } id)
        {
            assignee = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Role == UserRole.Support && u.Active, cancel);
            if (assignee is null)
            {
                return Problem.Invalid("assigneeId", "Requests can only be given to someone in support");
            }
        }

        if (text == "" && status == request.Status && form.AssigneeId == request.AssigneeId)
        {
            return Problem.Invalid("text", "Nothing has changed yet");
        }

        var oldStatus = request.Status;
        string? oldAssignee = request.Assignee?.Name;
        request.Status = status;
        request.AssigneeId = assignee?.Id;
        if (status == RequestStatus.Resolved)
        {
            // If the same thing happens again, it is a new problem.
            request.OpenFingerprint = null;
        }

        var kind = text == "" ? EntryKind.Change : form.Internal ? EntryKind.Note : EntryKind.Message;
        Add(request, kind, NullIfEmpty(text), oldStatus, oldAssignee, assignee?.Name, sendKey);
        if (await TrySaveAsync(cancel))
        {
            return Results.Json(await RequestViews.ForSupportAsync(db, number, cancel));
        }

        db.ChangeTracker.Clear();
        return await EntryAsync(number, sendKey, cancel) is not null
            ? Results.Json(await RequestViews.ForSupportAsync(db, number, cancel))
            : await ConflictAsync(number, cancel);
    }

    private async Task<IResult> ConflictAsync(int number, CancellationToken cancel) => Results.Json(
        new Conflict("changed_meanwhile", "This request changed while you had it open. Nothing of yours was saved yet",
            (await RequestViews.ForSupportAsync(db, number, cancel))!), statusCode: 412);

    private void Add(Request request, EntryKind kind, string? body, RequestStatus oldStatus, string? oldAssignee, string? newAssignee, Guid sendKey)
    {
        request.Version++;
        request.UpdatedAt = clock.GetUtcNow();
        bool statusChanged = request.Status != oldStatus;
        bool assigneeChanged = oldAssignee != newAssignee;
        db.RequestEntries.Add(new RequestEntry
        {
            RequestNumber = request.Number,
            Kind = kind,
            AuthorId = caller.UserId,
            At = request.UpdatedAt,
            Body = body,
            OldStatus = statusChanged ? oldStatus : null,
            NewStatus = statusChanged ? request.Status : null,
            OldAssignee = assigneeChanged ? oldAssignee : null,
            NewAssignee = assigneeChanged ? newAssignee : null,
            Version = request.Version,
            SendKey = sendKey,
        });
    }

    private Task<RequestEntry?> EntryAsync(int number, Guid sendKey, CancellationToken cancel) => db.RequestEntries.AsNoTracking()
        .FirstOrDefaultAsync(e => e.RequestNumber == number && e.AuthorId == caller.UserId && e.SendKey == sendKey, cancel);

    /// <summary>False if somebody else was faster, or if this very send is already stored.</summary>
    private async Task<bool> TrySaveAsync(CancellationToken cancel)
    {
        try
        {
            await db.SaveChangesAsync(cancel);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
        catch (DbUpdateException e) when (Violates(e, PortalDb.SameEntry))
        {
            return false;
        }
    }

    private static bool Violates(DbUpdateException e, params string[] rules) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: { } name } && rules.Contains(name);

    /// <summary>Null characters cannot be stored, and line ends differ between systems.</summary>
    private static string Clean(string? text) => (text ?? "").Replace("\0", "").Replace("\r\n", "\n").Trim();

    private static string? NullIfEmpty(string? text) => Clean(text) is { Length: > 0 } clean ? clean : null;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Blank();

    /// <summary>Upper and lower case or an extra line break do not make it another problem.</summary>
    public static string Fingerprint(params string?[] parts) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\u001f', parts.Select(p => Blank().Replace((p ?? "").Trim(), " ").ToLowerInvariant())))));
}
