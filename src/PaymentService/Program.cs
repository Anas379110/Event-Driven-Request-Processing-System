using Microsoft.EntityFrameworkCore;
using PaymentService;
using Shared.Boot;
using Shared.Outbox;
using Shared.Transport;

var builder = WebApplication.CreateBuilder(args);
var cs = builder.Configuration.GetConnectionString("Postgres")
    ?? builder.Configuration["DATABASE_URL"]
    ?? "Host=localhost;Database=payments";
builder.Services.AddDbContext<PaymentDb>(o => o.UseNpgsql(cs));
builder.Services.AddSingleton<IEventTransport>(sp =>
    TransportFactory.Create(builder.Configuration, sp.GetRequiredService<ILoggerFactory>().CreateLogger("Transport"), cs));
builder.Services.AddHostedService<OutboxPublisher<PaymentDb>>();
builder.Services.AddHostedService<PaymentConsumer>();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<PaymentDb>().Database.EnsureCreatedAsync();

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "payment" }));
app.MapGet("/payments/{orderId:guid}", async (Guid orderId, PaymentDb db) =>
    await db.Payments.Where(p => p.OrderId == orderId)
        .Select(p => new { p.Id, p.OrderId, Status = p.Status.ToString(), p.Amount, p.FailureReason, p.At }).ToListAsync());
app.Run();
public partial class Program { }
