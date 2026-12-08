#!/bin/bash
# Supervise: Kafka (KRaft) -> topics -> domain services -> gateway (public port).
set -e
export KAFKA_HEAP_OPTS="-Xmx176m -Xms176m"
export KAFKA_LOG_DIRS=/tmp/kafka-data

if [ ! -d "$KAFKA_LOG_DIRS" ]; then
  /opt/kafka/bin/kafka-storage.sh format -t edops-kraft-single -c /opt/kafka/config/kraft/server.properties --standalone > /dev/null
fi
# KRaft single-node config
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
KP
echo "[start] kafka starting"
/opt/kafka/bin/kafka-server-start.sh -daemon /tmp/kraft.properties
for i in $(seq 1 60); do
  /opt/kafka/bin/kafka-broker-api-versions.sh --bootstrap-server localhost:9092 > /dev/null 2>&1 && break
  sleep 2
done
echo "[start] kafka up, creating topics"
for t in orders payments inventory notifications dead-letter; do
  /opt/kafka/bin/kafka-topics.sh --bootstrap-server localhost:9092 --create --if-not-exists --topic $t --partitions 3 --replication-factor 1
done

export KAFKA_BOOTSTRAP_SERVERS=localhost:9092
# memory budget: ~55MB GC heap per service; container limit 512MB total
export DOTNET_GCHeapHardLimit=52428800
export DOTNET_GCConserveMemory=9
export DOTNET_gcServer=0

start_service () { # name port
  echo "[start] $1 on $2"
  PORT=$2 ASPNETCORE_URLS=http://127.0.0.1:$2 DATABASE_URL="$3" PAYMENT_CEILING="${PAYMENT_CEILING:-10000}" \
    /app/$1/$1 > /tmp/$1.log 2>&1 &
}
: "${DB_ORDERS:?set DB_ORDERS}"; : "${DB_PAYMENTS:?set DB_PAYMENTS}"; : "${DB_INVENTORY:?set DB_INVENTORY}"; : "${DB_NOTIFICATIONS:?set DB_NOTIFICATIONS}"
start_service OrderService 5001 "$DB_ORDERS"
start_service PaymentService 5002 "$DB_PAYMENTS"
start_service InventoryService 5003 "$DB_INVENTORY"
start_service NotificationService 5004 "$DB_NOTIFICATIONS"

echo "[start] gateway on $PORT"
ORDER_URL=http://127.0.0.1:5001 PAYMENT_URL=http://127.0.0.1:5002 \
INVENTORY_URL=http://127.0.0.1:5003 NOTIFICATION_URL=http://127.0.0.1:5004 \
ASPNETCORE_URLS=http://0.0.0.0:$PORT \
exec /app/ApiGateway/ApiGateway
