using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shared.Consumers;
using Shared.Contracts;
using Shared.Outbox;
using Shared.Transport;

namespace PaymentService;

/// <summary>
/// Handles PaymentRequested (charges; fails deterministically above the configured ceiling so
/// the saga compensation path is exercisable) and PaymentRefundRequested (saga compensation).
/// </summary>
public class PaymentConsumer : EventConsumer
{
    private readonly IServiceProvider _sp;
    private readonly decimal _ceiling;
    protected override string ConsumerGroup => "payment-service";
    protected override IReadOnlyList<string> Topics => new[] { TopicNames.Payments };

    public PaymentConsumer(IEventTransport t, IServiceProvider sp, IConfiguration cfg, ILogger<PaymentConsumer> log) : base(t, log)
    {
        _sp = sp;
        _ceiling = cfg.GetValue("PAYMENT_CEILING", 10_000m);
    }

    protected override async Task HandleAsync(TransportMessage m, CancellationToken ct)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentDb>();
        using var tx = await db.Database.BeginTransactionAsync(ct);

        if (Envelope.TryUnpack<PaymentRequested>(m.Json, out var req) && req is not null)
        {
            if (await db.Payments.AnyAsync(p => p.OrderId == req.OrderId && p.Status == PaymentStatus.Completed, ct))
                return; // idempotent: already charged
            if (req.Amount <= _ceiling)
            {
                var p = new Payment { OrderId = req.OrderId, Amount = req.Amount, Status = PaymentStatus.Completed };
                db.Payments.Add(p);
                OutboxWriter.Stage(db, TopicNames.Payments, req.OrderId.ToString(), new PaymentCompleted(req.OrderId, p.Id, DateTimeOffset.UtcNow));
            }
            else
            {
                var reason = $"amount {req.Amount} exceeds ceiling {_ceiling}";
                db.Payments.Add(new Payment { OrderId = req.OrderId, Amount = req.Amount, Status = PaymentStatus.Failed, FailureReason = reason });
                OutboxWriter.Stage(db, TopicNames.Payments, req.OrderId.ToString(), new PaymentFailed(req.OrderId, reason, DateTimeOffset.UtcNow));
            }
        }
        else if (Envelope.TryUnpack<PaymentRefundRequested>(m.Json, out var refund) && refund is not null)
        {
            var payment = await db.Payments.FirstOrDefaultAsync(p => p.OrderId == refund.OrderId && p.Status == PaymentStatus.Completed, ct);
            if (payment is not null)
            {
                payment.Status = PaymentStatus.Refunded;
                OutboxWriter.Stage(db, TopicNames.Payments, refund.OrderId.ToString(), new PaymentRefunded(refund.OrderId, DateTimeOffset.UtcNow));
            }
            else
            {
                // nothing to refund; still confirm so the saga can close
                OutboxWriter.Stage(db, TopicNames.Payments, refund.OrderId.ToString(), new PaymentRefunded(refund.OrderId, DateTimeOffset.UtcNow));
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

}
