#!/usr/bin/env bash
set -euo pipefail
make_ready() {
  for _ in {1..90}; do
    if curl -fsS --max-time 5 http://localhost:18080/health | jq -e '.status == "ok" and (.downstream | length == 4 and all(.[]; . == "ok"))'; then return 0; fi
    sleep 2
  done
  return 1
}
service_pid() {
  docker exec order-events-smoke pgrep -fx "/app/$1/$1"
}

docker network create order-events-smoke
docker run -d --name order-events-smoke-db --network order-events-smoke \
  -e POSTGRES_USER=test -e POSTGRES_PASSWORD=test-only postgres:16-alpine
for _ in {1..30}; do
  if docker exec order-events-smoke-db pg_isready -h 127.0.0.1 -U test; then break; fi
  sleep 2
done
for database in orders payments inventory notifications; do
  docker exec order-events-smoke-db createdb -U test "$database"
done
conn='Host=order-events-smoke-db;Username=test;Password=test-only;Database='
docker run -d --name order-events-smoke --memory=512m --cpus=.15 --network order-events-smoke \
  -p 127.0.0.1:18080:8080 \
  -e DB_ORDERS="${conn}orders" -e DB_PAYMENTS="${conn}payments" \
  -e DB_INVENTORY="${conn}inventory" -e DB_NOTIFICATIONS="${conn}notifications" order-events:smoke
make_ready
for service in OrderService PaymentService InventoryService NotificationService; do
  pid=$(service_pid "$service")
  docker exec order-events-smoke kill -KILL "$pid"
  for _ in {1..30}; do
    next=$(service_pid "$service" || true)
    if [[ -n "$next" && "$next" != "$pid" ]]; then break; fi
    sleep 2
  done
  [[ -n "$next" && "$next" != "$pid" ]]
  docker logs order-events-smoke 2>&1 | grep -F "${service} pid=${pid} stopped: signal KILL"
  make_ready
done
docker stop --time 12 order-events-smoke
[[ $(docker inspect -f '{{.State.ExitCode}}' order-events-smoke) == 0 ]]
