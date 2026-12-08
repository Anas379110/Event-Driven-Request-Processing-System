using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Transport;

namespace Shared.Consumers;

/// <summary>
/// Generic at-least-once consumer loop: polls the transport, dispatches each message to a typed
/// handler, acks only after the handler succeeds. Handler exceptions are logged and retried on
/// the next poll (message not acked); after 5 failures the message goes to the dead-letter topic.
/// </summary>
public abstract class EventConsumer : BackgroundService
{
    private readonly IEventTransport _transport;
    private readonly ILogger _log;
    private readonly Dictionary<string, int> _failures = new();
    protected abstract string ConsumerGroup { get; }
    protected abstract IReadOnlyList<string> Topics { get; }

    protected EventConsumer(IEventTransport transport, ILogger log) => (_transport, _log) = (transport, log);

    protected abstract Task HandleAsync(TransportMessage message, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            IReadOnlyList<TransportMessage> batch;
            try { batch = await _transport.PollAsync(ConsumerGroup, Topics, 10, stoppingToken); }
            catch (Exception ex)
            {
                _log.LogError("Poll failed ({G}): {E}", ConsumerGroup, ex.Message);
                await Task.Delay(1500, stoppingToken);
                continue;
            }
            foreach (var m in batch)
            {
                try
                {
                    await HandleAsync(m, stoppingToken);
                    await _transport.AckAsync(ConsumerGroup, m, stoppingToken);
                    _failures.Remove(m.Topic + m.Key + m.Offset);
                }
                catch (Exception ex)
                {
                    var id = m.Topic + m.Key + m.Offset;
                    var n = _failures[id] = _failures.GetValueOrDefault(id) + 1;
                    _log.LogWarning("Handler failed #{N} for {T}/{K}: {E}", n, m.Topic, m.Key, ex.Message);
                    if (n >= 5)
                    {
                        await _transport.PublishAsync(Contracts.TopicNames.DeadLetter, m.Key,
                            JsonSerializer.Serialize(new { source = m, error = ex.Message, group = ConsumerGroup }), stoppingToken);
                        await _transport.AckAsync(ConsumerGroup, m, stoppingToken);
                        _failures.Remove(id);
                    }
                    else break; // retry this message before newer ones (per-key order)
                }
            }
            if (batch.Count == 0) await Task.Delay(400, stoppingToken);
        }
    }
}
