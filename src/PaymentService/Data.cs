using Microsoft.EntityFrameworkCore;
using Shared.Outbox;

namespace PaymentService;

public enum PaymentStatus { Completed, Failed, Refunded }

public class Payment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; }
    public string? FailureReason { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

public class PaymentDb : DbContext
{
    public PaymentDb(DbContextOptions<PaymentDb> o) : base(o) { }
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
}
