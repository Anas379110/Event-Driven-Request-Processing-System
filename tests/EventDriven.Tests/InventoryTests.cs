using System.Text.Json;
using InventoryService;
using Microsoft.EntityFrameworkCore;
using Shared.Contracts;
using Shared.Transport;
using Xunit;
using Microsoft.Extensions.Logging.Abstractions;

namespace EventDriven.Tests;

public class InventoryTests
{
    private sealed class Harness : InventoryConsumer
    {
        public Harness(InventoryDb db, FakeTransport t) : base(t, Scope.Of(db), NullLogger<InventoryConsumer>.Instance) { }
        public Task Run(TransportMessage m) => HandleAsync(m, CancellationToken.None);
    }

    private static TransportMessage Msg<T>(T evt) =>
        new(TopicNames.Inventory, Guid.NewGuid().ToString(), Shared.Outbox.Envelope.Pack(evt), 1);

    private static InventoryDb Seeded()
    {
        var db = Db.New<InventoryDb>("inv");
        db.Stock.Add(new StockItem { Sku = "SKU-RED", Available = 10, Reserved = 0 });
        db.SaveChanges();
        return db;
    }

    [Fact]
    public async Task Reserve_success_updates_stock_and_stages_event()
    {
        var db = Seeded(); var t = new FakeTransport();
        var orderId = Guid.NewGuid();
        await new Harness(db, t).Run(Msg(new InventoryReserveRequested(orderId,
            new[] { new OrderItemDto("SKU-RED", 3, 10m) }, DateTimeOffset.UtcNow)));
        Assert.Equal(3, (await db.Stock.SingleAsync()).Reserved);
        Assert.Equal(1, await db.Reservations.CountAsync());
        Assert.True(Shared.Outbox.Envelope.TryUnpack<InventoryReserved>((await db.Outbox.SingleAsync()).Payload, out _));
    }

    [Fact]
    public async Task Insufficient_stock_fails_without_reserving()
    {
        var db = Seeded(); var t = new FakeTransport();
        await new Harness(db, t).Run(Msg(new InventoryReserveRequested(Guid.NewGuid(),
            new[] { new OrderItemDto("SKU-RED", 99, 10m) }, DateTimeOffset.UtcNow)));
        Assert.Equal(0, (await db.Stock.SingleAsync()).Reserved);
        Assert.Contains("insufficient stock", (await db.Outbox.SingleAsync()).Payload);
    }

    [Fact]
    public async Task Unknown_sku_fails()
    {
        var db = Seeded(); var t = new FakeTransport();
        await new Harness(db, t).Run(Msg(new InventoryReserveRequested(Guid.NewGuid(),
            new[] { new OrderItemDto("SKU-NOPE", 1, 10m) }, DateTimeOffset.UtcNow)));
        Assert.Contains("unknown sku", (await db.Outbox.SingleAsync()).Payload);
    }

    [Fact]
    public async Task Reserve_is_idempotent_per_order()
    {
        var db = Seeded(); var t = new FakeTransport();
        var orderId = Guid.NewGuid();
        var h = new Harness(db, t);
        var msg = Msg(new InventoryReserveRequested(orderId, new[] { new OrderItemDto("SKU-RED", 2, 10m) }, DateTimeOffset.UtcNow));
        await h.Run(msg); await h.Run(msg);
        Assert.Equal(2, (await db.Stock.SingleAsync()).Reserved);
        Assert.Equal(1, await db.Reservations.CountAsync());
    }

    [Fact]
    public async Task Release_returns_reserved_stock()
    {
        var db = Seeded(); var t = new FakeTransport();
        var orderId = Guid.NewGuid();
        var h = new Harness(db, t);
        await h.Run(Msg(new InventoryReserveRequested(orderId, new[] { new OrderItemDto("SKU-RED", 4, 10m) }, DateTimeOffset.UtcNow)));
        await h.Run(Msg(new InventoryReleaseRequested(orderId, new[] { new OrderItemDto("SKU-RED", 4, 10m) }, DateTimeOffset.UtcNow)));
        Assert.Equal(0, (await db.Stock.SingleAsync()).Reserved);
        Assert.True((await db.Reservations.SingleAsync()).Released);
    }
}
