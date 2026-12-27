namespace CustomerPortal.Data;

public enum Access
{
    /// <summary>Nobody is signed in: no business data at all.</summary>
    None,
    Customer,
    Support,

    /// <summary>The background job that copies ERP documents.</summary>
    Sync,
}

/// <summary>
/// On whose behalf this request talks to the database. Set once, from the account in the database, never from anything the
/// browser sends. PortalDb filters by it, and PostgreSQL checks it again with row level security.
/// </summary>
public sealed class Caller
{
    public Access Access { get; private set; } = Access.None;
    public string? CompanyNo { get; private set; }
    public int UserId { get; private set; }

    public static Caller ForSync() => new() { Access = Access.Sync };

    public void Become(User user)
    {
        UserId = user.Id;
        if (user.Role == UserRole.Support)
        {
            Access = Access.Support;
            CompanyNo = null;
        }
        else
        {
            Access = Access.Customer;
            CompanyNo = user.CompanyNo ?? throw new InvalidOperationException($"Customer account {user.Id} has no company");
        }
    }

    public void BecomeSync()
    {
        Access = Access.Sync;
        CompanyNo = null;
    }

    public void BecomeNobody()
    {
        Access = Access.None;
        CompanyNo = null;
        UserId = 0;
    }
}
