using Auction.AuditWorker.Data;
using Auction.AuditWorker.Messaging;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddDbContext<AuctionDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("AuctionDb")));
builder.Services.AddHostedService<AuditBackgroundService>();

var host = builder.Build();

await EnsureDatabaseReadyAsync(host.Services);

await host.RunAsync();

static async Task EnsureDatabaseReadyAsync(IServiceProvider services, int maxAttempts = 15)
{
    using var scope = services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitializer");
    var db = scope.ServiceProvider.GetRequiredService<AuctionDbContext>();

    for (var attempt = 1; ; attempt++)
    {
        try
        {
            db.Database.EnsureCreated();
            logger.LogInformation("Auction.AuditWorker connected to PostgreSQL (auction_db).");
            return;
        }
        catch (Exception ex) when (attempt < maxAttempts)
        {
            logger.LogWarning("Database not ready (attempt {Attempt}/{Max}): {Message}. Retrying in 3s...",
                attempt, maxAttempts, ex.Message);
            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }
}
