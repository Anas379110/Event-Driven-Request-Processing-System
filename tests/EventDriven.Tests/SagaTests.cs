using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OrderService;
using OrderService.Saga;
using Shared.Contracts;
using Shared.Outbox;
using Shared.Transport;
using Xunit;

namespace EventDriven.Tests;

public class SagaTests
{
    private sealed class Harness : OrderSagaConsumer
    {
        public Harness(OrderDb db) : base(new FakeTransport(), Scope.Of(db), NullLogger<OrderSagaConsumer>.Instance) { }
        public Task Run(TransportMessage m) => HandleAsync(m, CancellationToken.None);
    }

    private static async Task<(OrderDb, Guid)> PendingOrder()
    {
        var db = Db.New<OrderDb>("saga");
        var order = new Order
        {
            CustomerId = "cust-1", Status = OrderStatus.PaymentProcessing, TotalAmount = 30m,
            Lines = { new OrderLine { Sku = "SKU-RED", Quantity = 3, UnitPrice = 10m } },
        };
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return (db, order.Id);
    }

    [Fact]
    public async Task Payment_completed_advances_to_inventory_and_stages_reserve()
    {
        var (db, id) = await PendingOrder();
        await new Harness(db).Run(new TransportMessage(TopicNames.Payments, id.ToString(),
            Envelope.Pack(new PaymentCompleted(id, Guid.NewGuid(), DateTimeOffset.UtcNow)), 1));
        Assert.Equal(OrderStatus.InventoryReserving, (await db.Orders.SingleAsync()).Status);
        Assert.True(Envelope.TryUnpack<InventoryReserveRequested>((await db.Outbox.SingleAsync()).Payload, out var req));
        Assert.Equal("SKU-RED", req!.Items[0].Sku);
    }

    [Fact]
    public async Task Payment_failed_cancels_with_notification()
    {
        var (db, id) = await PendingOrder();
        await new Harness(db).Run(new TransportMessage(TopicNames.Payments, id.ToString(),
            Envelope.Pack(new PaymentFailed(id, "card declined", DateTimeOffset.UtcNow)), 1));
        var order = await db.Orders.SingleAsync();
        Assert.Equal(OrderStatus.Cancelled, order.Status);
        Assert.Contains("card declined", order.CancelReason);
        var outbox = await db.Outbox.ToListAsync();
        Assert.Contains(outbox, o => o.Payload.Contains(nameof(OrderCancelled)));
        Assert.Contains(outbox, o => o.Payload.Contains(nameof(NotificationRequested)));
    }

    [Fact]
    public async Task Inventory_failure_after_payment_triggers_refund_compensation()
    {
        var (db, id) = await PendingOrder();
        var h = new Harness(db);
        await h.Run(new TransportMessage(TopicNames.Payments, id.ToString(),
            Envelope.Pack(new PaymentCompleted(id, Guid.NewGuid(), DateTimeOffset.UtcNow)), 1));
        await h.Run(new TransportMessage(TopicNames.Inventory, id.ToString(),
            Envelope.Pack(new InventoryReservationFailed(id, "insufficient stock", DateTimeOffset.UtcNow)), 2));
        Assert.True(Envelope.TryUnpack<PaymentRefundRequested>(
            (await db.Outbox.OrderByDescending(o => o.CreatedAt).FirstAsync()).Payload, out var refund));
        Assert.Equal(30m, refund!.Amount);
    }

    [Fact]
    public async Task Inventory_reserved_confirms_order_and_notifies()
    {
        var (db, id) = await PendingOrder();
        var h = new Harness(db);
        await h.Run(new TransportMessage(TopicNames.Payments, id.ToString(),
            Envelope.Pack(new PaymentCompleted(id, Guid.NewGuid(), DateTimeOffset.UtcNow)), 1));
        await h.Run(new TransportMessage(TopicNames.Inventory, id.ToString(),
            Envelope.Pack(new InventoryReserved(id, DateTimeOffset.UtcNow)), 2));
        Assert.Equal(OrderStatus.Confirmed, (await db.Orders.SingleAsync()).Status);
        var outbox = await db.Outbox.ToListAsync();
        Assert.Contains(outbox, o => o.Payload.Contains(nameof(OrderConfirmed)));
        Assert.Contains(outbox, o => o.Payload.Contains("order-confirmed"));
    }

    [Fact]
    public async Task Stale_event_does_not_regress_a_confirmed_order()
    {
        var (db, id) = await PendingOrder();
        var h = new Harness(db);
        await h.Run(new TransportMessage(TopicNames.Payments, id.ToString(),
            Envelope.Pack(new PaymentCompleted(id, Guid.NewGuid(), DateTimeOffset.UtcNow)), 1));
        await h.Run(new TransportMessage(TopicNames.Inventory, id.ToString(),
            Envelope.Pack(new InventoryReserved(id, DateTimeOffset.UtcNow)), 2));
        // duplicate/old failure event arrives late — must not cancel a confirmed order
        await h.Run(new TransportMessage(TopicNames.Inventory, id.ToString(),
            Envelope.Pack(new InventoryReservationFailed(id, "late duplicate", DateTimeOffset.UtcNow)), 3));
        Assert.Equal(OrderStatus.Confirmed, (await db.Orders.SingleAsync()).Status);
    }
}
