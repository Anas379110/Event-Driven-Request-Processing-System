#!/usr/bin/env bash
set -euo pipefail

# Three unresponsive listeners and one deliberately closed loopback port.
# Run the actual gateway from the published image; no database or host network.
docker run -d --name order-events-health-probes --network order-events-smoke \
  python:3.12-alpine python -u -c '
import socket, threading, time

def stall(port):
    listener = socket.create_server(("0.0.0.0", port))
    while True:
        conn, _ = listener.accept()
        threading.Thread(target=hold, args=(conn,), daemon=True).start()

def hold(conn):
    with conn:
        time.sleep(8)

for port in (5001, 5002, 5003):
    threading.Thread(target=stall, args=(port,), daemon=True).start()
threading.Event().wait()
'
docker run -d --name order-events-health-gateway --network order-events-smoke \
  --entrypoint /app/ApiGateway/ApiGateway -p 127.0.0.1:18081:8080 \
  -e ASPNETCORE_URLS=http://0.0.0.0:8080 \
  -e ORDER_URL=http://order-events-health-probes:5001 \
  -e PAYMENT_URL=http://order-events-health-probes:5002 \
  -e INVENTORY_URL=http://order-events-health-probes:5003 \
  -e NOTIFICATION_URL=http://127.0.0.1:5004 order-events:smoke
for _ in {1..25}; do
  if curl -fsS --max-time 2 http://127.0.0.1:18081/ -o /tmp/order-events-health-root; then break; fi
  sleep 1
done
# A serial implementation would take around 9s (3 stalled services x 3s).
body=$(mktemp)
read -r status elapsed < <(curl -sS --max-time 7 -o "$body" -w '%{http_code} %{time_total}\n' http://127.0.0.1:18081/health)
[[ "$status" == 503 ]]
awk -v time="$elapsed" 'BEGIN { exit !(time < 6) }'
jq -e '. == {status:"degraded",service:"gateway",downstream:{order:"timeout",payment:"timeout",inventory:"timeout",notification:"connection_refused"}}' "$body"
printf 'Health response classified all probes in %ss\n' "$elapsed"
