using Microsoft.EntityFrameworkCore;
using Shared.Outbox;

namespace InventoryService;

public class StockItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Sku { get; set; }
    public int Available { get; set; }
    public int Reserved { get; set; }
}

public class Reservation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public required string Sku { get; set; }
    public int Quantity { get; set; }
    public bool Released { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

public class InventoryDb : DbContext
{
    public InventoryDb(DbContextOptions<InventoryDb> o) : base(o) { }
    public DbSet<StockItem> Stock => Set<StockItem>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<StockItem>().HasIndex(s => s.Sku).IsUnique();
        b.Entity<StockItem>().HasData(
            new StockItem { Id = Guid.Parse("11111111-1111-1111-1111-111111111111"), Sku = "SKU-RED", Available = 100, Reserved = 0 },
            new StockItem { Id = Guid.Parse("22222222-2222-2222-2222-222222222222"), Sku = "SKU-BLUE", Available = 50, Reserved = 0 },
            new StockItem { Id = Guid.Parse("33333333-3333-3333-3333-333333333333"), Sku = "SKU-GREEN", Available = 25, Reserved = 0 });
    }
}
