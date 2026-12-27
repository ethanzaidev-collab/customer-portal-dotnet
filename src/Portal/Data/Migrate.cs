using CustomerPortal.Auth;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CustomerPortal.Data;

/// <summary>
/// "Portal migrate": runs once before the portal starts, as the owner of the database. The portal itself signs in as portal_app,
/// which can neither change tables nor get around row level security.
/// </summary>
public static class Migrate
{
    public static async Task<int> RunAsync()
    {
        var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
        string owner = configuration.GetConnectionString("Owner") ?? throw new InvalidOperationException("ConnectionStrings__Owner is not set");
        string password = configuration["AppPassword"] ?? throw new InvalidOperationException("AppPassword is not set");
        await RunAsync(owner, password, configuration.GetValue("Demo", false));
        Console.WriteLine("The database is up to date");
        return 0;
    }

    public static async Task RunAsync(string ownerConnection, string appPassword, bool demo)
    {
        await using var db = new PortalDb(new DbContextOptionsBuilder<PortalDb>().UseNpgsql(ownerConnection).Options, Caller.ForSync());
        await db.Database.MigrateAsync();

        await using var connection = new NpgsqlConnection(ownerConnection);
        await connection.OpenAsync();
        await using var quote = new NpgsqlCommand("SELECT format('ALTER ROLE portal_app LOGIN PASSWORD %L', $1)", connection);
        quote.Parameters.AddWithValue(appPassword);
        await using var alter = new NpgsqlCommand((string)(await quote.ExecuteScalarAsync())!, connection);
        await alter.ExecuteNonQueryAsync();

        if (demo)
        {
            await Demo.CreateAsync(db);
        }
    }
}
