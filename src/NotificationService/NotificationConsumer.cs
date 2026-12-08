using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shared.Consumers;
using Shared.Contracts;
using Shared.Outbox;
using Shared.Transport;

namespace NotificationService;

/// <summary>Records a notification per NotificationRequested; idempotent per order+kind.</summary>
public class NotificationConsumer : EventConsumer
{
    private readonly IServiceProvider _sp;
    protected override string ConsumerGroup => "notification-service";
    protected override IReadOnlyList<string> Topics => new[] { TopicNames.Notifications };

    public NotificationConsumer(IEventTransport t, IServiceProvider sp, ILogger<NotificationConsumer> log) : base(t, log) => _sp = sp;

    protected override async Task HandleAsync(TransportMessage m, CancellationToken ct)
    {
        if (!Envelope.TryUnpack<NotificationRequested>(m.Json, out var req) || req is null) return;
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationDb>();
        if (await db.Notifications.AnyAsync(n => n.OrderId == req.OrderId && n.Kind == req.Kind, ct))
            return; // idempotent
        db.Notifications.Add(new Notification { OrderId = req.OrderId, CustomerId = req.CustomerId, Kind = req.Kind, Message = req.Message });
        await db.SaveChangesAsync(ct);
    }

}
