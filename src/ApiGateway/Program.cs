using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

string Order = builder.Configuration["ORDER_URL"] ?? "http://localhost:5001";
string Payment = builder.Configuration["PAYMENT_URL"] ?? "http://localhost:5002";
string Inventory = builder.Configuration["INVENTORY_URL"] ?? "http://localhost:5003";
string Notification = builder.Configuration["NOTIFICATION_URL"] ?? "http://localhost:5004";

builder.Services.AddReverseProxy().LoadFromMemory(new[]
{
    Route("orders", "/orders/{**rest}", "order"),
    Route("payments", "/payments/{**rest}", "payment"),
    Route("stock", "/stock/{**rest}", "inventory"),
    Route("reservations", "/reservations/{**rest}", "inventory"),
    Route("notifications", "/notifications/{**rest}", "notification"),
}, new[]
{
    Cluster("order", Order), Cluster("payment", Payment), Cluster("inventory", Inventory), Cluster("notification", Notification),
});
builder.Services.AddHttpClient("hc").ConfigureHttpClient(c => c.Timeout = TimeSpan.FromSeconds(3));

var app = builder.Build();

app.MapGet("/health", async (IHttpClientFactory f) =>
{
    var targets = new Dictionary<string, string>
    {
        ["order"] = Order, ["payment"] = Payment, ["inventory"] = Inventory, ["notification"] = Notification,
    };
    var results = new Dictionary<string, string>();
    foreach (var (name, url) in targets)
    {
        try
        {
            using var r = await f.CreateClient("hc").GetAsync($"{url}/health");
            results[name] = r.IsSuccessStatusCode ? "ok" : $"unhealthy:{(int)r.StatusCode}";
        }
        catch { results[name] = "down"; }
    }
    var ok = results.Values.All(v => v == "ok");
    return Results.Json(new { status = ok ? "ok" : "degraded", service = "gateway", downstream = results }, statusCode: ok ? 200 : 503);
});

app.MapGet("/", () => Results.Json(new
{
    service = "Event-Driven Order Processing System",
    architecture = "Microservices · Kafka event bus · Saga orchestration · Outbox pattern",
    endpoints = new[]
    {
        "POST /orders", "GET /orders", "GET /orders/{id}",
        "GET /payments/{orderId}", "GET /stock", "GET /reservations/{orderId}",
        "GET /notifications", "GET /notifications/{orderId}", "GET /health",
    },
}));

app.MapReverseProxy();
app.Run();

static Yarp.ReverseProxy.Configuration.RouteConfig Route(string id, string path, string clusterId) => new()
{
    RouteId = id,
    ClusterId = clusterId,
    Match = new() { Path = path },
};
static Yarp.ReverseProxy.Configuration.ClusterConfig Cluster(string id, string url) => new()
{
    ClusterId = id,
    Destinations = new Dictionary<string, Yarp.ReverseProxy.Configuration.DestinationConfig> { ["d1"] = new() { Address = url } },
};
public partial class Program { }
