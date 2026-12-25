using System.Text.Json.Serialization;
using Auction.Hub.Hubs;
using Auction.Hub.Messaging;

var builder = WebApplication.CreateBuilder(args);

// ---------- RabbitMQ consumer
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddHostedService<HubRabbitMqConsumer>();

// ---------- SignalR
builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ---------- CORS: SignalR dùng credentials nên không được AllowAnyOrigin()
// "*" (mặc định dev) => chấp nhận mọi origin (kể cả file://); production hãy liệt kê origin cụ thể.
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

// Web Dashboard: wwwroot/index.html được phục vụ tại "/"
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/info", () => Results.Ok(new { service = "Auction.Hub", hub = "/hubs/auction", dashboard = "/", status = "Running" }));
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Auction.Hub", time = DateTime.UtcNow }));
app.MapHub<AuctionSignalRHub>("/hubs/auction");

app.Run();
