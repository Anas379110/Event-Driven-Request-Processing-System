using Microsoft.Extensions.Configuration;

namespace Shared.Boot;

/// <summary>
/// Resolves the service's Postgres connection string. If the string carries no
/// Password= entry, the password is appended from the DB_PASSWORD environment
/// variable, so deploys can keep the secret in a separate env var from config.
/// </summary>
public static class DbConfig
{
    public static string Resolve(IConfiguration cfg, string fallbackDb)
    {
        var cs = cfg.GetConnectionString("Postgres")
            ?? cfg["DATABASE_URL"]
            ?? $"Host=localhost;Database={fallbackDb}";
        if (!cs.Contains("Password=", StringComparison.OrdinalIgnoreCase))
        {
            var pw = cfg["DB_PASSWORD"];
            if (!string.IsNullOrEmpty(pw)) cs += ";Password=" + pw;
        }
        return cs;
    }

    /// <summary>
    /// Resolves the shared event-bus connection string for the Postgres transport:
    /// EVENT_BUS_URL when set (all services point at one shared bus database),
    /// otherwise the service's own connection string. Same DB_PASSWORD append rule.
    /// </summary>
    public static string ResolveBus(IConfiguration cfg, string serviceConnection)
    {
        var cs = cfg["EVENT_BUS_URL"];
        if (string.IsNullOrWhiteSpace(cs)) return serviceConnection;
        if (!cs.Contains("Password=", StringComparison.OrdinalIgnoreCase))
        {
            var pw = cfg["DB_PASSWORD"];
            if (!string.IsNullOrEmpty(pw)) cs += ";Password=" + pw;
        }
        return cs;
    }
}
