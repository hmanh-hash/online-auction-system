using System.Text.Json.Serialization;
using Auction.Api.Data;
using Auction.Api.Grpc;
using Auction.Api.Messaging;
using Auction.Api.Middleware;
using Auction.Api.Services;
using Auction.Contracts.Protos;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// ---------- MVC + Swagger + Exception Handler
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// ---------- PostgreSQL / EF Core
builder.Services.AddDbContext<AuctionDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("AuctionDb")));

// ---------- gRPC client -> BidValidation.Service
builder.Services.AddGrpcClient<BidValidator.BidValidatorClient>(o =>
    o.Address = new Uri(builder.Configuration["GrpcServices:BidValidation"] ?? "http://localhost:5001"));
builder.Services.AddScoped<BidValidationClient>();

// ---------- RabbitMQ Publisher (SignalR consumer chạy tách biệt ở dịch vụ Auction.Hub)
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<RabbitMqConnectionProvider>();
builder.Services.AddSingleton<IRabbitMqPublisher, RabbitMqPublisher>();

// ---------- Domain services + scheduler
builder.Services.Configure<AuctionExpirationOptions>(builder.Configuration.GetSection(AuctionExpirationOptions.SectionName));
builder.Services.AddScoped<AuctionService>();
builder.Services.AddHostedService<AuctionExpirationWorker>();

// ---------- CORS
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

// Tự động tạo schema (EnsureCreated) khi khởi động, trước khi các BackgroundService chạy
await app.Services.InitializeDatabaseAsync();

app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();
app.UseCors();

app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "Auction.Api", time = DateTime.UtcNow })).ExcludeFromDescription();
app.MapControllers();

app.Run();
