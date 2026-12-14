using CampusCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CampusCare.Infrastructure.Seed;

public class DatabaseInitializer(AppDbContext db, DataSeeder seeder, IConfiguration config, ILogger<DatabaseInitializer> logger)
{
    /// <summary>
    /// Creates the schema (migrations if any exist, otherwise EnsureCreated) and loads demo data
    /// when Database:SeedDemoData is true. Retries because MySQL in Docker may still be starting.
    /// </summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (db.Database.GetMigrations().Any()) await db.Database.MigrateAsync(ct);
                else await db.Database.EnsureCreatedAsync(ct);
                break;
            }
            catch (Exception ex) when (attempt < 10)
            {
                logger.LogWarning("Database not ready (attempt {Attempt}/10): {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3), ct);
            }
        }

        if (config.GetValue("Database:SeedDemoData", true))
            await seeder.SeedAsync(ct);
    }
}
