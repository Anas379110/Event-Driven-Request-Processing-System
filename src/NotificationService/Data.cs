using Microsoft.EntityFrameworkCore;
using Shared.Outbox;

namespace NotificationService;

public class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public required string CustomerId { get; set; }
    public required string Kind { get; set; }
    public required string Message { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

public class NotificationDb : DbContext
{
    public NotificationDb(DbContextOptions<NotificationDb> o) : base(o) { }
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
}
