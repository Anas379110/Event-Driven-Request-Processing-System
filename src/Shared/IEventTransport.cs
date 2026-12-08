namespace Shared.Transport;

public interface IEventTransport
{
    Task PublishAsync(string topic, string key, string json, CancellationToken ct = default);
    Task<IReadOnlyList<TransportMessage>> PollAsync(string consumerGroup, IReadOnlyList<string> topics, int maxBatch, CancellationToken ct);
    Task AckAsync(string consumerGroup, TransportMessage message, CancellationToken ct = default);
}

public record TransportMessage(string Topic, string Key, string Json, long Offset);
