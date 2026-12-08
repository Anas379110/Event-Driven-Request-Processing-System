using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shared.Transport;

namespace Shared.PostgresBus;

/// <summary>
/// Postgres-backed transport fallback (KAFKA_BOOTSTRAP_SERVERS unset): a polled events table
/// with consumer-group cursors. At-least-once, same publish/poll/ack contract as Kafka.
/// </summary>
public sealed class PostgresTransport : IEventTransport
{
    private readonly string _cs;
    public PostgresTransport(string connectionString) => _cs = connectionString;

    public async Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(_cs);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS bus_events (
              id BIGSERIAL PRIMARY KEY,
              topic TEXT NOT NULL,
              key TEXT NOT NULL,
              payload TEXT NOT NULL,
              at TIMESTAMPTZ NOT NULL DEFAULT now());
            CREATE INDEX IF NOT EXISTS ix_bus_events_id ON bus_events(id);
            CREATE TABLE IF NOT EXISTS bus_cursors (
              consumer_group TEXT PRIMARY KEY,
              last_id BIGINT NOT NULL DEFAULT 0);
            """;
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task PublishAsync(string topic, string key, string json, CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(_cs);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO bus_events(topic,key,payload) VALUES (@t,@k,@p)";
        cmd.Parameters.AddWithValue("t", topic);
        cmd.Parameters.AddWithValue("k", key);
        cmd.Parameters.AddWithValue("p", json);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<TransportMessage>> PollAsync(string consumerGroup, IReadOnlyList<string> topics, int maxBatch, CancellationToken ct)
    {
        await using var db = new NpgsqlConnection(_cs);
        await db.OpenAsync(ct);
        long cursor;
        await using (var c0 = db.CreateCommand())
        {
            c0.CommandText = "INSERT INTO bus_cursors(consumer_group) VALUES (@g) ON CONFLICT DO NOTHING; SELECT last_id FROM bus_cursors WHERE consumer_group=@g";
            c0.Parameters.AddWithValue("g", consumerGroup);
            cursor = (long)(await c0.ExecuteScalarAsync(ct))!;
        }
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id, topic, key, payload FROM bus_events WHERE id > @c AND topic = ANY(@t) ORDER BY id LIMIT @n";
        cmd.Parameters.AddWithValue("c", cursor);
        cmd.Parameters.AddWithValue("t", topics.ToArray());
        cmd.Parameters.AddWithValue("n", maxBatch);
        var batch = new List<TransportMessage>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            batch.Add(new TransportMessage(r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(0)));
        return batch;
    }

    public async Task AckAsync(string consumerGroup, TransportMessage message, CancellationToken ct = default)
    {
        await using var db = new NpgsqlConnection(_cs);
        await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "UPDATE bus_cursors SET last_id = GREATEST(last_id, @i) WHERE consumer_group=@g";
        cmd.Parameters.AddWithValue("i", message.Offset);
        cmd.Parameters.AddWithValue("g", consumerGroup);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
