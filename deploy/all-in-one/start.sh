#!/bin/bash
# Gateway binds the public port during startup. The four domain services
# stay on loopback and share the Postgres-backed event transport.
set -e
export PORT=${PORT:-8080}
export DOTNET_GCHeapHardLimit=0x3200000 # 50 MiB; the runtime parses env values as hex
export DOTNET_GCConserveMemory=9
export DOTNET_gcServer=0

: "${DB_ORDERS:?set DB_ORDERS}"; : "${DB_PAYMENTS:?set DB_PAYMENTS}"
: "${DB_INVENTORY:?set DB_INVENTORY}"; : "${DB_NOTIFICATIONS:?set DB_NOTIFICATIONS}"
export EVENT_BUS_URL="${EVENT_BUS_URL:-$DB_NOTIFICATIONS}"

services=(OrderService PaymentService InventoryService NotificationService)
declare -A ports=( [OrderService]=5001 [PaymentService]=5002 [InventoryService]=5003 [NotificationService]=5004 )
declare -A databases=( [OrderService]="$DB_ORDERS" [PaymentService]="$DB_PAYMENTS" [InventoryService]="$DB_INVENTORY" [NotificationService]="$DB_NOTIFICATIONS" )
declare -A pids started due backoff

shutdown() {
  trap '' TERM INT
  local pid deadline=$((SECONDS + 8)) live
  local children=("${pids[@]}" "$GATEWAY_PID")
  for pid in "${children[@]}"; do kill -TERM "$pid" 2>/dev/null || :; done
  while (( SECONDS < deadline )); do
    live=0
    for pid in "${children[@]}"; do
      if kill -0 "$pid" 2>/dev/null; then live=1; fi
    done
    (( live )) || break
    sleep 1
  done
  for pid in "${children[@]}"; do kill -KILL "$pid" 2>/dev/null || :; done
  for pid in "${children[@]}"; do wait "$pid" 2>/dev/null || :; done
}

start_service() {
  local name=$1 port=${ports[$1]}
  PORT="$port" ASPNETCORE_URLS="http://127.0.0.1:$port" DATABASE_URL="${databases[$name]}" \
    PAYMENT_CEILING="${PAYMENT_CEILING:-10000}" \
    "/app/$name/$name" > >(sed -u "s/^/[$name] /") 2>&1 &
  pids[$name]=$!
  started[$name]=$SECONDS
  printf '[supervisor] %s started pid=%s on port %s\n' "$name" "${pids[$name]}" "$port"
}

ORDER_URL=http://127.0.0.1:5001 PAYMENT_URL=http://127.0.0.1:5002 \
INVENTORY_URL=http://127.0.0.1:5003 NOTIFICATION_URL=http://127.0.0.1:5004 \
ASPNETCORE_URLS="http://0.0.0.0:$PORT" \
  /app/ApiGateway/ApiGateway > >(sed -u 's/^/[gateway] /') 2>&1 &
GATEWAY_PID=$!
trap 'shutdown; exit 0' TERM INT
printf '[supervisor] Gateway started pid=%s on port %s\n' "$GATEWAY_PID" "$PORT"

for name in "${services[@]}"; do
  backoff[$name]=2
  start_service "$name"
done

while kill -0 "$GATEWAY_PID" 2>/dev/null; do
  for name in "${services[@]}"; do
    if [[ -v pids[$name] ]]; then
      pid=${pids[$name]}
      if kill -0 "$pid" 2>/dev/null; then continue; fi
      status=0
      wait "$pid" || status=$?
      unset 'pids[$name]'
      if (( SECONDS - started[$name] >= 60 )); then backoff[$name]=2; fi
      delay=${backoff[$name]}
      due[$name]=$((SECONDS + delay))
      backoff[$name]=$((delay < 15 ? delay * 2 : 30))
      reason="exit status $status"
      if (( status > 128 && status < 193 )); then
        signal=$(kill -l "$((status - 128))" 2>/dev/null || printf unknown)
        reason="signal $signal (status $status)"
      fi
      printf '[supervisor] %s pid=%s stopped: %s; retry in %ss\n' "$name" "$pid" "$reason" "$delay" >&2
    elif (( SECONDS >= due[$name] )); then
      start_service "$name"
    fi
  done
  sleep 1
done

status=0
wait "$GATEWAY_PID" || status=$?
printf '[supervisor] Gateway exited (status %s); shutting down\n' "$status" >&2
shutdown
exit "$((status == 0 ? 1 : status))"
