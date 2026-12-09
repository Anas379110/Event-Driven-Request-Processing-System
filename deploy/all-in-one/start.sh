#!/bin/bash
# Boot order: API gateway FIRST (the public port answers within seconds, so the
# host's health check passes during boot), then Kafka (KRaft single broker),
# topics, and the four domain services. The gateway's /health reports
# "degraded" until every downstream service is healthy.
# Every startup step logs visibly: silent startup output hid the first two
# deploy failures, so each stage prints markers and long-running processes
# have their logs tailed into the container log.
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

export KAFKA_HEAP_OPTS="-Xmx160m -Xms160m"
export KAFKA_LOG_DIRS=/tmp/kafka-data

# KRaft single-node config (storage format and broker MUST use the same file)
cat > /tmp/kraft.properties <<KP
process.roles=broker,controller
node.id=1
controller.quorum.voters=1@localhost:9093
listeners=PLAINTEXT://:9092,CONTROLLER://:9093
advertised.listeners=PLAINTEXT://localhost:9092
controller.listener.names=CONTROLLER
offsets.topic.replication.factor=1
auto.create.topics.enable=true
log.dirs=$KAFKA_LOG_DIRS
num.partitions=3
log.retention.hours=1
log.segment.bytes=67108864
KP

if [ ! -f "$KAFKA_LOG_DIRS/meta.properties" ]; then
  echo "[start] formatting kafka storage"
  /opt/kafka/bin/kafka-storage.sh format -t edops-kraft-single -c /tmp/kraft.properties 2>&1 | sed 's/^/[kafka-format] /'
fi

echo "[start] kafka broker starting (log tailed below)"
/opt/kafka/bin/kafka-server-start.sh /tmp/kraft.properties > /tmp/kafka-broker.log 2>&1 &
KAFKA_PID=$!
tail -n +1 -f /tmp/kafka-broker.log 2>/dev/null | sed 's/^/[kafka] /' &

broker_up=0
for i in $(seq 1 150); do
  if /opt/kafka/bin/kafka-broker-api-versions.sh --bootstrap-server localhost:9092 > /dev/null 2>&1; then
    echo "[start] kafka broker up after ~$((i*2))s"
    broker_up=1
    break
  fi
  if ! kill -0 $KAFKA_PID 2>/dev/null; then
    echo "[start] FATAL: kafka broker process exited while starting (see [kafka] log lines above)"
    exit 1
  fi
  if [ $((i % 15)) -eq 0 ]; then echo "[start] still waiting for kafka broker ($((i*2))s elapsed)"; fi
  sleep 2
done
if [ "$broker_up" != "1" ]; then
  echo "[start] FATAL: kafka broker did not answer on localhost:9092 within 300s"
  exit 1
fi

echo "[start] creating topics"
for t in orders payments inventory notifications dead-letter; do
  /opt/kafka/bin/kafka-topics.sh --bootstrap-server localhost:9092 --create --if-not-exists --topic $t --partitions 3 --replication-factor 1 2>&1 | sed 's/^/[topics] /'
done

export KAFKA_BOOTSTRAP_SERVERS=localhost:9092

start_service () { # name port
  echo "[start] $1 on $2 (log tailed below)"
  PORT=$2 ASPNETCORE_URLS=http://127.0.0.1:$2 DATABASE_URL="$3" PAYMENT_CEILING="${PAYMENT_CEILING:-10000}" \
    /app/$1/$1 > /tmp/$1.log 2>&1 &
  tail -n +1 -f /tmp/$1.log 2>/dev/null | sed "s/^/[$1] /" &
}
: "${DB_ORDERS:?set DB_ORDERS}"; : "${DB_PAYMENTS:?set DB_PAYMENTS}"; : "${DB_INVENTORY:?set DB_INVENTORY}"; : "${DB_NOTIFICATIONS:?set DB_NOTIFICATIONS}"
start_service OrderService 5001 "$DB_ORDERS"
start_service PaymentService 5002 "$DB_PAYMENTS"
start_service InventoryService 5003 "$DB_INVENTORY"
start_service NotificationService 5004 "$DB_NOTIFICATIONS"

echo "[start] boot complete; gateway serves the public port, /health turns ok when all services answer"
wait $GATEWAY_PID
