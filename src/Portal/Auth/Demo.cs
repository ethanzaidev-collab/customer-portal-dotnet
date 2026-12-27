using CustomerPortal.Data;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Auth;

/// <summary>Invented people at invented companies. Only created, and only shown on the sign-in page, when Demo is on.</summary>
public static class Demo
{
    public const string Password = "demo-only";

    private static readonly (string No, string Name)[] Companies =
    [
        ("10100001", "Brennholt Maschinenbau"),
        ("10100002", "Tessalo Packaging"),
        ("10100003", "Kelpin Robotics"),
        ("10100004", "Marrowby Conveyors"),
    ];

    private static readonly (string Email, string Name, string? CompanyNo)[] People =
    [
        ("anna.reuter@brennholt.example", "Anna Reuter", "10100001"),
        ("piet.lammers@brennholt.example", "Piet Lammers", "10100001"),
        ("marco.vieri@tessalo.example", "Marco Vieri", "10100002"),
        ("yuki.arata@kelpin.example", "Yuki Arata", "10100003"),
        ("helen.dace@marrowby.example", "Helen Dace", "10100004"),
        ("ines.falk@torvane.example", "Ines Falk", null),
        ("jonas.wirth@torvane.example", "Jonas Wirth", null),
    ];

    public static IReadOnlyList<DemoAccount> Accounts { get; } = People.Select(p => new DemoAccount(p.Email, p.Name,
        p.CompanyNo is null ? "Torvane Linear, customer support" : Companies.Single(c => c.No == p.CompanyNo).Name, Password)).ToList();

    public static async Task CreateAsync(PortalDb db)
    {
        if (await db.Users.AnyAsync())
        {
            return;
        }

        db.Companies.AddRange(Companies.Select(c => new Company { CompanyNo = c.No, Name = c.Name }));
        var users = People.ToDictionary(p => p.Name, p => new User
        {
            Email = p.Email,
            Name = p.Name,
            PasswordHash = SignIn.Hash(Password),
            Role = p.CompanyNo is null ? UserRole.Support : UserRole.Customer,
            CompanyNo = p.CompanyNo,
        });
        db.Users.AddRange(users.Values);
        await db.SaveChangesAsync();
        db.Requests.AddRange(DemoRequests.Create(users, TimeProvider.System.GetUtcNow()));
        await db.SaveChangesAsync();
    }
}
