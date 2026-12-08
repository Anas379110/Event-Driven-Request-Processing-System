using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Shared.Transport;

namespace EventDriven.Tests;

public sealed class FakeTransport : IEventTransport
{
    public readonly List<(string Topic, string Key, string Json)> Published = new();
    public Task PublishAsync(string topic, string key, string json, CancellationToken ct = default)
    { Published.Add((topic, key, json)); return Task.CompletedTask; }
    public Task<IReadOnlyList<TransportMessage>> PollAsync(string g, IReadOnlyList<string> t, int n, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<TransportMessage>>(Array.Empty<TransportMessage>());
    public Task AckAsync(string g, TransportMessage m, CancellationToken ct = default) => Task.CompletedTask;
}

public static class Db
{
    public static T New<T>(string name) where T : DbContext
    {
        var opts = new DbContextOptionsBuilder<T>().UseInMemoryDatabase(name + Guid.NewGuid())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)).Options;
        return (T)Activator.CreateInstance(typeof(T), opts)!;
    }
}

public sealed class Scope : IServiceProvider, IServiceScope, IServiceScopeFactory, IDisposable
{
    private readonly IServiceProvider _inner;
    public Scope(IServiceProvider inner) => _inner = inner;
    public object? GetService(Type t) => t == typeof(IServiceScopeFactory) ? this : _inner.GetService(t);
    public IServiceScope CreateScope() => this;
    public IServiceProvider ServiceProvider => this;
    public void Dispose() { }

    public static Scope Of(params object[] services)
    {
        var dict = services.ToDictionary(s => s.GetType(), s => s);
        // also register by DbContext base-typed concrete type
        return new Scope(new DictProvider(dict));
    }
    private sealed class DictProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _d;
        public DictProvider(Dictionary<Type, object> d) => _d = d;
        public object? GetService(Type t) => _d.TryGetValue(t, out var v) ? v : null;
    }
}

public static class Cfg
{
    public static IConfiguration Empty() => new ConfigurationBuilder().Build();
}
