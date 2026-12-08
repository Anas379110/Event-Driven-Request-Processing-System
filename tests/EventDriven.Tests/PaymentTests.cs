using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PaymentService;
using Shared.Contracts;
using Shared.Transport;
using Xunit;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Configuration;

namespace EventDriven.Tests;

public class PaymentTests
{
    private sealed class Harness : PaymentConsumer
    {
        public Harness(PaymentDb db, FakeTransport t, decimal ceiling) : base(t, Scope.Of(db),
            new Microsoft.Extensions.Configuration.ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PAYMENT_CEILING"] = ceiling.ToString() }).Build(),
            NullLogger<PaymentConsumer>.Instance) { }
        public Task Run(TransportMessage m) => HandleAsync(m, CancellationToken.None);
    }

    private static TransportMessage Msg<T>(T evt) =>
        new(TopicNames.Payments, Guid.NewGuid().ToString(), Shared.Outbox.Envelope.Pack(evt), 1);

    [Fact]
    public async Task Charge_under_ceiling_completes_and_stages_event()
    {
        var db = Db.New<PaymentDb>("pay"); var t = new FakeTransport();
        var orderId = Guid.NewGuid();
        await new Harness(db, t, 1000m).Run(Msg(new PaymentRequested(orderId, 500m, DateTimeOffset.UtcNow)));
        Assert.Equal(PaymentStatus.Completed, (await db.Payments.SingleAsync()).Status);
        var payload = (await db.Outbox.SingleAsync()).Payload;
        Assert.True(Shared.Outbox.Envelope.TryUnpack<PaymentCompleted>(payload, out var evt));
        Assert.Equal(orderId, evt!.OrderId);
    }

    [Fact]
    public async Task Charge_over_ceiling_fails_with_reason()
    {
        var db = Db.New<PaymentDb>("pay"); var t = new FakeTransport();
        var orderId = Guid.NewGuid();
        await new Harness(db, t, 1000m).Run(Msg(new PaymentRequested(orderId, 5000m, DateTimeOffset.UtcNow)));
        Assert.Equal(PaymentStatus.Failed, (await db.Payments.SingleAsync()).Status);
        Assert.Contains("exceeds ceiling", (await db.Outbox.SingleAsync()).Payload);
    }

    [Fact]
    public async Task Charge_is_idempotent_per_order()
    {
        var db = Db.New<PaymentDb>("pay"); var t = new FakeTransport();
        var orderId = Guid.NewGuid();
        var h = new Harness(db, t, 1000m);
        await h.Run(Msg(new PaymentRequested(orderId, 100m, DateTimeOffset.UtcNow)));
        await h.Run(Msg(new PaymentRequested(orderId, 100m, DateTimeOffset.UtcNow)));
        Assert.Equal(1, await db.Payments.CountAsync());
    }

    [Fact]
    public async Task Refund_marks_payment_and_confirms()
    {
        var db = Db.New<PaymentDb>("pay"); var t = new FakeTransport();
        var orderId = Guid.NewGuid();
        var h = new Harness(db, t, 1000m);
        await h.Run(Msg(new PaymentRequested(orderId, 100m, DateTimeOffset.UtcNow)));
        await h.Run(Msg(new PaymentRefundRequested(orderId, 100m, DateTimeOffset.UtcNow)));
        Assert.Equal(PaymentStatus.Refunded, (await db.Payments.SingleAsync()).Status);
        Assert.Contains(await db.Outbox.ToListAsync(), o => o.Payload.Contains("PaymentRefunded"));
    }
}
