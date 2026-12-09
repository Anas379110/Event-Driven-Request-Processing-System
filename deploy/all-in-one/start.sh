#!/bin/bash
# All-in-one free-host boot: API gateway FIRST (the public port answers within
# seconds so the host health check passes during boot), then the four domain
# services on the Postgres-backed event transport (no Kafka in this shape:
# KAFKA_BOOTSTRAP_SERVERS stays unset; see Dockerfile note for the evidence).
# Every stage logs visibly; service logs are tailed into the container log.
set -e
export PORT=${PORT:-8080}

# memory budget: ~50MB GC heap per .NET process; container limit 512MB total
export DOTNET_GCHeapHardLimit=52428800
export DOTNET_GCConserveMemory=9
export DOTNET_gcServer=0

echo "[start] gateway on $PORT (boot mode: downstream services still starting)"
ORDER_URL=http://127.0.0.1:5001 PAYMENT_URL=http://127.0.0.1:5002 \
INVENTORY_URL=http://127.0.0.1:5003 NOTIFICATION_URL=http://127.0.0.1:5004 \
ASPNETCORE_URLS=http://0.0.0.0:$PORT \
/app/ApiGateway/ApiGateway > /tmp/gateway.log 2>&1 &
GATEWAY_PID=$!
echo "[start] gateway pid $GATEWAY_PID"
tail -n +1 -f /tmp/gateway.log 2>/dev/null | sed 's/^/[gateway] /' &

: "${DB_ORDERS:?set DB_ORDERS}"; : "${DB_PAYMENTS:?set DB_PAYMENTS}"; : "${DB_INVENTORY:?set DB_INVENTORY}"; : "${DB_NOTIFICATIONS:?set DB_NOTIFICATIONS}"

# Shared event bus: one Postgres database carries bus_events + bus_cursors for
# all services (default: the notifications database; overridable via EVENT_BUS_URL).
export EVENT_BUS_URL="${EVENT_BUS_URL:-$DB_NOTIFICATIONS}"
echo "[start] event transport: Postgres-backed bus (Kafka not configured in this shape)"

start_service () { # name port
  echo "[start] $1 on $2 (log tailed below)"
  PORT=$2 ASPNETCORE_URLS=http://127.0.0.1:$2 DATABASE_URL="$3" PAYMENT_CEILING="${PAYMENT_CEILING:-10000}" \
    /app/$1/$1 > /tmp/$1.log 2>&1 &
  tail -n +1 -f /tmp/$1.log 2>/dev/null | sed "s/^/[$1] /" &
}
start_service OrderService 5001 "$DB_ORDERS"
start_service PaymentService 5002 "$DB_PAYMENTS"
start_service InventoryService 5003 "$DB_INVENTORY"
start_service NotificationService 5004 "$DB_NOTIFICATIONS"

echo "[start] boot complete; gateway serves the public port, /health turns ok when all services answer"
wait $GATEWAY_PID
