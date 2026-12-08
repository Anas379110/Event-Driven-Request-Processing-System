using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shared.Transport;

namespace Shared.Outbox;

public class OutboxMessage
{
    [Key] public Guid Id { get; set; } = Guid.NewGuid();
    public required string Topic { get; set; }
    public required string Key { get; set; }
    public required string Payload { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
    public int Attempts { get; set; }
}

public static class OutboxWriter
{
    /// <summary>Stage an event in the outbox inside the caller's current DbContext transaction.</summary>
    public static void Stage<T>(DbContext db, string topic, string key, T evt)
    {
        db.Set<OutboxMessage>().Add(new OutboxMessage
        {
            Topic = topic,
            Key = key,
            Payload = JsonSerializer.Serialize(evt),
        });
    }
}

/// <summary>Publishes staged outbox rows to the transport with bounded retry; marks SentAt on success.</summary>
public sealed class OutboxPublisher<TContext> : BackgroundService where TContext : DbContext
{
    private readonly IServiceProvider _sp;
    private readonly IEventTransport _transport;
    private readonly ILogger<OutboxPublisher<TContext>> _log;

    public OutboxPublisher(IServiceProvider sp, IEventTransport transport, ILogger<OutboxPublisher<TContext>> log)
        => (_sp, _transport, _log) = (sp, transport, log);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _sp.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TContext>();
                var pending = await db.Set<OutboxMessage>()
                    .Where(m => m.SentAt == null && m.Attempts < 10)
                    .OrderBy(m => m.CreatedAt).Take(20).ToListAsync(stoppingToken);
                foreach (var m in pending)
                {
                    try
                    {
                        await _transport.PublishAsync(m.Topic, m.Key, m.Payload, stoppingToken);
                        m.SentAt = DateTimeOffset.UtcNow;
                    }
                    catch (Exception ex)
                    {
                        m.Attempts++;
                        _log.LogWarning("Outbox publish failed (attempt {A}) to {T}: {E}", m.Attempts, m.Topic, ex.Message);
                    }
                }
                if (pending.Count > 0) await db.SaveChangesAsync(stoppingToken);
                await Task.Delay(pending.Count == 20 ? 50 : 500, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _log.LogError("Outbox loop error: {E}", ex.Message);
                await Task.Delay(2000, stoppingToken);
            }
        }
    }
}
