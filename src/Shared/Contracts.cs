namespace Shared.Contracts;

public record OrderItemDto(string Sku, int Quantity, decimal UnitPrice);

public record OrderCreated(Guid OrderId, string CustomerId, IReadOnlyList<OrderItemDto> Items, decimal TotalAmount, DateTimeOffset At);
public record PaymentRequested(Guid OrderId, decimal Amount, DateTimeOffset At);
public record PaymentCompleted(Guid OrderId, Guid PaymentId, DateTimeOffset At);
public record PaymentFailed(Guid OrderId, string Reason, DateTimeOffset At);
public record InventoryReserveRequested(Guid OrderId, IReadOnlyList<OrderItemDto> Items, DateTimeOffset At);
public record InventoryReserved(Guid OrderId, DateTimeOffset At);
public record InventoryReservationFailed(Guid OrderId, string Reason, DateTimeOffset At);
public record InventoryReleaseRequested(Guid OrderId, IReadOnlyList<OrderItemDto> Items, DateTimeOffset At);
public record OrderConfirmed(Guid OrderId, DateTimeOffset At);
public record OrderCancelled(Guid OrderId, string Reason, DateTimeOffset At);
public record NotificationRequested(Guid OrderId, string CustomerId, string Kind, string Message, DateTimeOffset At);

public static class TopicNames
{
    public const string Orders = "orders";
    public const string Payments = "payments";
    public const string Inventory = "inventory";
    public const string Notifications = "notifications";
    public const string DeadLetter = "dead-letter";
}

public record PaymentRefundRequested(Guid OrderId, decimal Amount, DateTimeOffset At);
public record PaymentRefunded(Guid OrderId, DateTimeOffset At);
