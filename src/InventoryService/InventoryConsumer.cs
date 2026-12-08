using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shared.Consumers;
using Shared.Contracts;
using Shared.Outbox;
using Shared.Transport;

namespace InventoryService;

/// <summary>
/// Handles InventoryReserveRequested (atomic stock check + reservation inside one transaction)
/// and InventoryReleaseRequested (compensation: return reserved stock).
/// </summary>
public class InventoryConsumer : EventConsumer
{
    private readonly IServiceProvider _sp;
    protected override string ConsumerGroup => "inventory-service";
    protected override IReadOnlyList<string> Topics => new[] { TopicNames.Inventory };

    public InventoryConsumer(IEventTransport t, IServiceProvider sp, ILogger<InventoryConsumer> log) : base(t, log) => _sp = sp;

    protected override async Task HandleAsync(TransportMessage m, CancellationToken ct)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDb>();
        using var tx = await db.Database.BeginTransactionAsync(ct);

        if (Envelope.TryUnpack<InventoryReserveRequested>(m.Json, out var req) && req is not null)
        {
            if (await db.Reservations.AnyAsync(r => r.OrderId == req.OrderId && !r.Released, ct))
                return; // idempotent: already reserved
            var skus = req.Items.Select(i => i.Sku).ToList();
            var stock = await db.Stock.Where(s => skus.Contains(s.Sku)).ToListAsync(ct);
            var missing = req.Items.FirstOrDefault(i => !stock.Any(s => s.Sku == i.Sku));
            var shortfall = req.Items.FirstOrDefault(i =>
                stock.FirstOrDefault(s => s.Sku == i.Sku) is { } s && s.Available - s.Reserved < i.Quantity);

            if (missing is not null)
            {
                OutboxWriter.Stage(db, TopicNames.Inventory, req.OrderId.ToString(),
                    new InventoryReservationFailed(req.OrderId, $"unknown sku {missing.Sku}", DateTimeOffset.UtcNow));
            }
            else if (shortfall is not null)
            {
                OutboxWriter.Stage(db, TopicNames.Inventory, req.OrderId.ToString(),
                    new InventoryReservationFailed(req.OrderId, $"insufficient stock for {shortfall.Sku}", DateTimeOffset.UtcNow));
            }
            else
            {
                foreach (var i in req.Items)
                {
                    stock.First(s => s.Sku == i.Sku).Reserved += i.Quantity;
                    db.Reservations.Add(new Reservation { OrderId = req.OrderId, Sku = i.Sku, Quantity = i.Quantity });
                }
                OutboxWriter.Stage(db, TopicNames.Inventory, req.OrderId.ToString(),
                    new InventoryReserved(req.OrderId, DateTimeOffset.UtcNow));
            }
        }
        else if (Envelope.TryUnpack<InventoryReleaseRequested>(m.Json, out var rel) && rel is not null)
        {
            var reservations = await db.Reservations.Where(r => r.OrderId == rel.OrderId && !r.Released).ToListAsync(ct);
            foreach (var r in reservations)
            {
                var s = await db.Stock.FirstOrDefaultAsync(x => x.Sku == r.Sku, ct);
                if (s is not null) s.Reserved -= r.Quantity;
                r.Released = true;
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

}
