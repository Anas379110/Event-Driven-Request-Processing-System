using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shared.Consumers;
using Shared.Contracts;
using Shared.Outbox;
using Shared.Transport;

namespace OrderService.Saga;

/// <summary>
/// Order saga orchestrator: drives Pending -> PaymentProcessing -> InventoryReserving ->
/// Confirmed, with compensation (refund + cancellation) on any failure leg.
/// </summary>
public sealed class OrderSagaConsumer : EventConsumer
{
    private readonly IServiceProvider _sp;
    protected override string ConsumerGroup => "order-saga";
    protected override IReadOnlyList<string> Topics => new[] { TopicNames.Payments, TopicNames.Inventory };

    public OrderSagaConsumer(IEventTransport t, IServiceProvider sp, ILogger<OrderSagaConsumer> log) : base(t, log) => _sp = sp;

    protected override async Task HandleAsync(TransportMessage m, CancellationToken ct)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDb>();
        using var tx = await db.Database.BeginTransactionAsync(ct);

        if (m.Topic == TopicNames.Payments)
        {
            if (Try<PaymentCompleted>(m, out var ok))
            {
                var order = await LoadAsync(db, ok!.OrderId, ct);
                if (order.Status == OrderStatus.PaymentProcessing)
                {
                    order.Status = OrderStatus.InventoryReserving;
                    OutboxWriter.Stage(db, TopicNames.Inventory, ok.OrderId.ToString(),
                        new InventoryReserveRequested(ok.OrderId, Lines(order), DateTimeOffset.UtcNow));
                }
            }
            else if (Try<PaymentFailed>(m, out var fail))
            {
                var order = await LoadAsync(db, fail!.OrderId, ct);
                Cancel(db, order, $"payment failed: {fail.Reason}");
            }
            else if (Try<PaymentRefunded>(m, out var refund))
            {
                var order = await LoadAsync(db, refund!.OrderId, ct);
                if (order.Status != OrderStatus.Cancelled)
                    Cancel(db, order, "inventory unavailable; payment refunded");
            }
        }
        else // inventory
        {
            if (Try<InventoryReserved>(m, out var ok))
            {
                var order = await LoadAsync(db, ok!.OrderId, ct);
                if (order.Status == OrderStatus.InventoryReserving)
                {
                    order.Status = OrderStatus.Confirmed;
                    OutboxWriter.Stage(db, TopicNames.Orders, ok.OrderId.ToString(), new OrderConfirmed(ok.OrderId, DateTimeOffset.UtcNow));
                    OutboxWriter.Stage(db, TopicNames.Notifications, ok.OrderId.ToString(),
                        new NotificationRequested(ok.OrderId, order.CustomerId, "order-confirmed", $"Order {ok.OrderId} confirmed", DateTimeOffset.UtcNow));
                }
            }
            else if (Try<InventoryReservationFailed>(m, out var fail))
            {
                var order = await LoadAsync(db, fail!.OrderId, ct);
                if (order.Status == OrderStatus.InventoryReserving)
                {
                    // compensation: refund the payment already taken
                    OutboxWriter.Stage(db, TopicNames.Payments, fail.OrderId.ToString(),
                        new PaymentRefundRequested(fail.OrderId, order.TotalAmount, DateTimeOffset.UtcNow));
                }
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void Cancel(OrderDb db, Order order, string reason)
    {
        if (order.Status == OrderStatus.Cancelled) return;
        order.Status = OrderStatus.Cancelled;
        order.CancelReason = reason;
        OutboxWriter.Stage(db, TopicNames.Orders, order.Id.ToString(), new OrderCancelled(order.Id, reason, DateTimeOffset.UtcNow));
        OutboxWriter.Stage(db, TopicNames.Notifications, order.Id.ToString(),
            new NotificationRequested(order.Id, order.CustomerId, "order-cancelled", $"Order {order.Id} cancelled: {reason}", DateTimeOffset.UtcNow));
    }

    private static IReadOnlyList<OrderItemDto> Lines(Order o) =>
        o.Lines.Select(l => new OrderItemDto(l.Sku, l.Quantity, l.UnitPrice)).ToList();

    private async Task<Order> LoadAsync(OrderDb db, Guid id, CancellationToken ct) =>
        await db.Orders.Include(o => o.Lines).FirstOrDefaultAsync(o => o.Id == id, ct)
        ?? throw new InvalidOperationException($"order {id} not found");

    private static bool Try<T>(TransportMessage m, out T? evt)
    {
        evt = default;
        try { evt = JsonSerializer.Deserialize<T>(m.Json); return evt is not null; }
        catch { return false; }
    }
}
