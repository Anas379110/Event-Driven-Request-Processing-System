using Microsoft.EntityFrameworkCore;
using OrderService;
using OrderService.Saga;
using Shared.Boot;
using Shared.Contracts;
using Shared.Outbox;
using Shared.Transport;

var builder = WebApplication.CreateBuilder(args);
var cs = builder.Configuration.GetConnectionString("Postgres")
    ?? builder.Configuration["DATABASE_URL"]
    ?? "Host=localhost;Database=orders";
builder.Services.AddDbContext<OrderDb>(o => o.UseNpgsql(cs));
builder.Services.AddSingleton<IEventTransport>(sp =>
    TransportFactory.Create(builder.Configuration, sp.GetRequiredService<ILoggerFactory>().CreateLogger("Transport"), cs));
builder.Services.AddHostedService<OutboxPublisher<OrderDb>>();
builder.Services.AddHostedService<OrderSagaConsumer>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<OrderDb>().Database.EnsureCreatedAsync();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "order" }));

app.MapPost("/orders", async (CreateOrderRequest req, OrderDb db) =>
{
    if (req.Items.Count == 0) return Results.BadRequest(new { error = "items required" });
    if (req.Items.Any(i => i.Quantity <= 0 || i.UnitPrice < 0)) return Results.BadRequest(new { error = "invalid item" });
    var order = new Order
    {
        CustomerId = req.CustomerId,
        TotalAmount = req.Items.Sum(i => i.Quantity * i.UnitPrice),
        Status = OrderStatus.PaymentProcessing,
        Lines = req.Items.Select(i => new OrderLine { Sku = i.Sku, Quantity = i.Quantity, UnitPrice = i.UnitPrice }).ToList(),
    };
    using var tx = await db.Database.BeginTransactionAsync();
    db.Orders.Add(order);
    OutboxWriter.Stage(db, TopicNames.Payments, order.Id.ToString(),
        new PaymentRequested(order.Id, order.TotalAmount, DateTimeOffset.UtcNow));
    await db.SaveChangesAsync();
    await tx.CommitAsync();
    return Results.Accepted($"/orders/{order.Id}", new { order.Id, order.Status, order.TotalAmount });
});

app.MapGet("/orders/{id:guid}", async (Guid id, OrderDb db) =>
    await db.Orders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id) is { } o
        ? Results.Ok(new
        {
            o.Id, o.CustomerId, Status = o.Status.ToString(), o.CancelReason, o.TotalAmount, o.CreatedAt,
            Lines = o.Lines.Select(l => new { l.Sku, l.Quantity, l.UnitPrice })
        })
        : Results.NotFound());

app.MapGet("/orders", async (OrderDb db, int? take) =>
    await db.Orders.OrderByDescending(o => o.CreatedAt).Take(Math.Clamp(take ?? 50, 1, 200))
        .Select(o => new { o.Id, o.CustomerId, Status = o.Status.ToString(), o.TotalAmount, o.CreatedAt }).ToListAsync());

app.Run();

public record CreateOrderRequest(string CustomerId, List<OrderItemDto> Items);
public partial class Program { }
