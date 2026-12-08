using Microsoft.EntityFrameworkCore;
using NotificationService;
using Shared.Boot;
using Shared.Outbox;
using Shared.Transport;

var builder = WebApplication.CreateBuilder(args);
var cs = builder.Configuration.GetConnectionString("Postgres")
    ?? builder.Configuration["DATABASE_URL"]
    ?? "Host=localhost;Database=notifications";
builder.Services.AddDbContext<NotificationDb>(o => o.UseNpgsql(cs));
builder.Services.AddSingleton<IEventTransport>(sp =>
    TransportFactory.Create(builder.Configuration, sp.GetRequiredService<ILoggerFactory>().CreateLogger("Transport"), cs));
builder.Services.AddHostedService<OutboxPublisher<NotificationDb>>();
builder.Services.AddHostedService<NotificationConsumer>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<NotificationDb>().Database.EnsureCreatedAsync();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "notification" }));
app.MapGet("/notifications", async (NotificationDb db, int? take) =>
    await db.Notifications.OrderByDescending(n => n.At).Take(Math.Clamp(take ?? 50, 1, 200))
        .Select(n => new { n.OrderId, n.CustomerId, n.Kind, n.Message, n.At }).ToListAsync());
app.MapGet("/notifications/{orderId:guid}", async (Guid orderId, NotificationDb db) =>
    await db.Notifications.Where(n => n.OrderId == orderId)
        .Select(n => new { n.CustomerId, n.Kind, n.Message, n.At }).ToListAsync());
app.Run();
public partial class Program { }
