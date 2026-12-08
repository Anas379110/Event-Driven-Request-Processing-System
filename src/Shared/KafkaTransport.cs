using System.Collections.Concurrent;
using Confluent.Kafka;
using Shared.Transport;

namespace Shared.Kafka;

/// <summary>Kafka-backed transport (Confluent.Kafka). Used when KAFKA_BOOTSTRAP_SERVERS is set.</summary>
public sealed class KafkaTransport : IEventTransport, IDisposable
{
    private readonly IProducer<string, string> _producer;
    private readonly ConsumerConfig _consumerConfig;
    private readonly ConcurrentDictionary<string, IConsumer<string, string>> _consumers = new();

    public KafkaTransport(string bootstrapServers, string? username, string? password)
    {
        var security = string.IsNullOrEmpty(username)
            ? SecurityProtocol.Plaintext
            : SecurityProtocol.SaslSsl;
        _producer = new ProducerBuilder<string, string>(new ProducerConfig
        {
            BootstrapServers = bootstrapServers,
            SecurityProtocol = security,
            SaslMechanism = string.IsNullOrEmpty(username) ? null : SaslMechanism.ScramSha256,
            SaslUsername = username,
            SaslPassword = password,
            Acks = Acks.All,
            EnableIdempotence = true,
        }).Build();
        _consumerConfig = new ConsumerConfig
        {
            BootstrapServers = bootstrapServers,
            SecurityProtocol = security,
            SaslMechanism = string.IsNullOrEmpty(username) ? null : SaslMechanism.ScramSha256,
            SaslUsername = username,
            SaslPassword = password,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
        };
    }

    public async Task PublishAsync(string topic, string key, string json, CancellationToken ct = default)
    {
        var result = await _producer.ProduceAsync(topic, new Message<string, string> { Key = key, Value = json }, ct);
        if (result.Status != PersistenceStatus.Persisted)
            throw new InvalidOperationException($"Kafka publish to {topic} not persisted: {result.Status}");
    }

    public Task<IReadOnlyList<TransportMessage>> PollAsync(string consumerGroup, IReadOnlyList<string> topics, int maxBatch, CancellationToken ct)
    {
        var consumer = _consumers.GetOrAdd(consumerGroup, g =>
        {
            var c = new ConsumerBuilder<string, string>(new ConsumerConfig(_consumerConfig) { GroupId = g }).Build();
            c.Subscribe(topics);
            return c;
        });
        var batch = new List<TransportMessage>(maxBatch);
        while (batch.Count < maxBatch)
        {
            ConsumeResult<string, string>? cr;
            try { cr = consumer.Consume(batch.Count == 0 ? TimeSpan.FromSeconds(1) : TimeSpan.FromMilliseconds(100)); }
            catch (ConsumeException) { throw; }
            if (cr is null) break;
            batch.Add(new TransportMessage(cr.Topic, cr.Message.Key ?? "", cr.Message.Value, cr.Offset.Value));
        }
        _last[consumerGroup] = batch;
        return Task.FromResult<IReadOnlyList<TransportMessage>>(batch);
    }

    private readonly ConcurrentDictionary<string, List<TransportMessage>> _last = new();

    public Task AckAsync(string consumerGroup, TransportMessage message, CancellationToken ct = default)
    {
        if (_consumers.TryGetValue(consumerGroup, out var c))
            c.Commit();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
        foreach (var c in _consumers.Values) { c.Close(); c.Dispose(); }
    }
}
