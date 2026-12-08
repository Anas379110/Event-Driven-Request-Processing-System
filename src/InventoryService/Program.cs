using Microsoft.EntityFrameworkCore;
using InventoryService;
using Shared.Boot;
using Shared.Outbox;
using Shared.Transport;

var builder = WebApplication.CreateBuilder(args);
var cs = builder.Configuration.GetConnectionString("Postgres")
    ?? builder.Configuration["DATABASE_URL"]
    ?? "Host=localhost;Database=inventory";
builder.Services.AddDbContext<InventoryDb>(o => o.UseNpgsql(cs));
builder.Services.AddSingleton<IEventTransport>(sp =>
    TransportFactory.Create(builder.Configuration, sp.GetRequiredService<ILoggerFactory>().CreateLogger("Transport"), cs));
builder.Services.AddHostedService<OutboxPublisher<InventoryDb>>();
builder.Services.AddHostedService<InventoryConsumer>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<InventoryDb>().Database.EnsureCreatedAsync();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "inventory" }));
app.MapGet("/stock", async (InventoryDb db) =>
    await db.Stock.OrderBy(s => s.Sku).Select(s => new { s.Sku, s.Available, s.Reserved, Free = s.Available - s.Reserved }).ToListAsync());
app.MapGet("/reservations/{orderId:guid}", async (Guid orderId, InventoryDb db) =>
    await db.Reservations.Where(r => r.OrderId == orderId).Select(r => new { r.Sku, r.Quantity, r.Released, r.At }).ToListAsync());
app.Run();
public partial class Program { }
