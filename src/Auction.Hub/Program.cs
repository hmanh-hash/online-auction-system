using System.Text.Json.Serialization;
using Auction.Hub.Hubs;
using Auction.Hub.Messaging;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddHostedService<AuctionEventsSignalRConsumer>();

builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// SignalR cần AllowCredentials => không dùng AllowAnyOrigin
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    if (allowedOrigins.Length == 0 || allowedOrigins.Contains("*"))
        p.SetIsOriginAllowed(_ => true);
    else
        p.WithOrigins(allowedOrigins);
    p.AllowAnyHeader().AllowAnyMethod().AllowCredentials();
}));

var app = builder.Build();

app.UseCors();

app.MapGet("/", () => Results.Ok(new { service = "Auction.Hub", hub = "/hubs/auction", status = "Running" }));
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Auction.Hub", time = DateTime.UtcNow }));
app.MapHub<AuctionHub>("/hubs/auction");

app.Run();
