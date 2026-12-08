using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Shared.Kafka;
using Shared.PostgresBus;
using Shared.Transport;

namespace Shared.Boot;

public static class TransportFactory
{
    public static IEventTransport Create(IConfiguration cfg, ILogger log, string? postgresConnection)
    {
        var servers = cfg["KAFKA_BOOTSTRAP_SERVERS"];
        if (!string.IsNullOrWhiteSpace(servers))
        {
            log.LogInformation("Transport: Kafka at {S}", servers);
            return new KafkaTransport(servers, cfg["KAFKA_USERNAME"], cfg["KAFKA_PASSWORD"]);
        }
        if (string.IsNullOrWhiteSpace(postgresConnection))
            throw new InvalidOperationException("Set KAFKA_BOOTSTRAP_SERVERS or a Postgres connection string.");
        log.LogInformation("Transport: Postgres-backed event bus (Kafka not configured)");
        var pg = new PostgresTransport(postgresConnection);
        pg.EnsureSchemaAsync().GetAwaiter().GetResult();
        return pg;
    }
}
