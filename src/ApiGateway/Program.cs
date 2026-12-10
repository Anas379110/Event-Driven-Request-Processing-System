using System.Net.Sockets;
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

var healthTargets = new (string Name, string Url)[]
{
    ("order", Order), ("payment", Payment), ("inventory", Inventory), ("notification", Notification),
};
app.MapGet("/health", async (IHttpClientFactory factory, CancellationToken cancellationToken) =>
{
    using var client = factory.CreateClient("hc");
    var probes = await Task.WhenAll(healthTargets.Select(async target =>
        (target.Name, Status: await CheckHealthAsync(client, target.Url, cancellationToken))));
    var results = probes.ToDictionary(probe => probe.Name, probe => probe.Status);
    var ok = results.Values.All(status => status == "ok");
    return Results.Json(new { status = ok ? "ok" : "degraded", service = "gateway", downstream = results }, statusCode: ok ? 200 : 503);
});

app.MapGet("/", () => Results.Content(LandingHtml(), "text/html"));

app.MapGet("/api", () => Results.Json(new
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

static async Task<string> CheckHealthAsync(HttpClient client, string url, CancellationToken cancellationToken)
{
    try
    {
        using var response = await client.GetAsync($"{url.TrimEnd('/')}/health", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        return response.IsSuccessStatusCode ? "ok" : $"unhealthy:{(int)response.StatusCode}";
    }
    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
    {
        return "timeout";
    }
    catch (HttpRequestException ex) when (ex.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused })
    {
        return "connection_refused";
    }
    catch (HttpRequestException)
    {
        return "unreachable";
    }
}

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
static string LandingHtml() => """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Event-Driven Order Processing System</title>
<style>
  :root { --bg:#0b1020; --card:#131a30; --line:#233055; --txt:#e6ebf7; --mut:#9aa7c7; --acc:#4f8cff; --ok:#2fbf71; }
  * { box-sizing:border-box; margin:0; padding:0; }
  body { background:var(--bg); color:var(--txt); font:15px/1.6 -apple-system,Segoe UI,Roboto,Helvetica,Arial,sans-serif; }
  .wrap { max-width:880px; margin:0 auto; padding:48px 20px 64px; }
  .pill { display:inline-flex; align-items:center; gap:8px; background:var(--card); border:1px solid var(--line); border-radius:999px; padding:6px 14px; font-size:13px; color:var(--mut); }
  .dot { width:9px; height:9px; border-radius:50%; background:#8a93a8; }
  .dot.on { background:var(--ok); box-shadow:0 0 8px var(--ok); }
  h1 { font-size:34px; letter-spacing:-0.5px; margin:22px 0 10px; }
  .sub { color:var(--mut); font-size:16px; max-width:640px; }
  .grid { display:grid; grid-template-columns:repeat(auto-fit,minmax(190px,1fr)); gap:14px; margin:32px 0; }
  .card { background:var(--card); border:1px solid var(--line); border-radius:12px; padding:16px 18px; }
  .card b { display:block; font-size:13px; text-transform:uppercase; letter-spacing:1px; color:var(--acc); margin-bottom:6px; }
  .card span { color:var(--mut); font-size:14px; }
  h2 { font-size:19px; margin:8px 0 14px; }
  table { width:100%; border-collapse:collapse; background:var(--card); border:1px solid var(--line); border-radius:12px; overflow:hidden; }
  td { padding:10px 16px; border-bottom:1px solid var(--line); font-size:14px; }
  tr:last-child td { border-bottom:none; }
  td.m { font-family:ui-monospace,SFMono-Regular,Menlo,monospace; color:var(--acc); white-space:nowrap; width:230px; }
  .links { margin-top:30px; display:flex; gap:12px; flex-wrap:wrap; }
  a.btn { background:var(--acc); color:#fff; text-decoration:none; padding:10px 20px; border-radius:9px; font-weight:600; font-size:14px; }
  a.ghost { background:transparent; border:1px solid var(--line); color:var(--txt); }
  .foot { margin-top:44px; color:var(--mut); font-size:13px; }
</style>
</head>
<body>
<div class="wrap">
  <span class="pill"><span class="dot" id="dot"></span><span id="status">Checking service health…</span></span>
  <h1>Event-Driven Order Processing System</h1>
  <p class="sub">A production-style microservices backend: four independent services coordinate every order through a Kafka event bus, saga orchestration and the outbox pattern, behind a single API gateway.</p>
  <div class="grid">
    <div class="card"><b>Architecture</b><span>Microservices + API gateway</span></div>
    <div class="card"><b>Messaging</b><span>Kafka event bus, outbox pattern</span></div>
    <div class="card"><b>Consistency</b><span>Saga orchestration across services</span></div>
    <div class="card"><b>Data</b><span>One PostgreSQL database per service</span></div>
  </div>
  <h2>API endpoints</h2>
  <table>
    <tr><td class="m">POST /orders</td><td>Place an order; starts the saga across payment, inventory and notification</td></tr>
    <tr><td class="m">GET /orders · /orders/{id}</td><td>List orders or fetch one</td></tr>
    <tr><td class="m">GET /payments/{orderId}</td><td>Payment record produced by the saga</td></tr>
    <tr><td class="m">GET /stock · /reservations/{orderId}</td><td>Inventory levels and the reservation for an order</td></tr>
    <tr><td class="m">GET /notifications · /{orderId}</td><td>Notifications emitted by the order flow</td></tr>
    <tr><td class="m">GET /health</td><td>Gateway plus downstream health, live</td></tr>
    <tr><td class="m">GET /api</td><td>Machine-readable service index</td></tr>
  </table>
  <div class="links">
    <a class="btn" href="/api">API index</a>
    <a class="btn ghost" href="/health">Health</a>
    <a class="btn ghost" href="https://github.com/Anas379110/Event-Driven-Request-Processing-System">Source on GitHub</a>
  </div>
  <p class="foot">Event-Driven Order Processing System · served by the API gateway</p>
</div>
<script>
fetch('/health').then(function(r){
  var d=document.getElementById('dot'), s=document.getElementById('status');
  if(r.ok){ d.className='dot on'; s.textContent='All services live'; }
  else { s.textContent='Degraded — one or more services unreachable'; }
}).catch(function(){ document.getElementById('status').textContent='Health check unavailable'; });
</script>
</body>
</html>
""";

public partial class Program { }

