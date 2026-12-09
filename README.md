# Event-Driven Order Processing System
**Event-Driven Order Processing System** · Classification: Backend

## Project Overview
Order system implemented with Microservices using Kafka as the Event Bus. An order placed at the API gateway flows through a saga: Order creates it, Payment authorizes it, Inventory reserves stock, Notification confirms it — with refund + release compensation if any step fails.

## Architecture
- **ApiGateway** (YARP reverse proxy) — single public entry; routes to the services and aggregates `/health`.
- **OrderService** — order API + saga orchestrator with stale-event protection and refund compensation.
- **PaymentService** — payment authorization with a configurable ceiling; every request is idempotent.
- **InventoryService** — stock reservation and release.
- **NotificationService** — consumes saga events and records notifications.
- **Shared** — type-tagged event envelope, Outbox pattern for transactional consistency, DLQ consumer, Kafka transport with a Postgres-backed fallback transport.

Messaging is Kafka-native: topics per domain (`orders`, `payments`, `inventory`, `notifications`, `dead-letter`).

## Quality
- 14 automated tests (payment, inventory, saga incl. stale-event protection and idempotency) — all green in CI.
- GitHub Actions CI: build + tests, plus per-service Docker build matrix.
- Published all-in-one container image: `ghcr.io/anas379110/event-driven-order-processing:latest` (all four services + gateway on one container; built and pushed by CI).

## Run locally (full stack)
```
docker compose up --build
```
Starts real Kafka (KRaft mode), Postgres, all four services and the gateway. Then:
```
curl -X POST http://localhost:8080/orders -H "Content-Type: application/json" \
  -d '{"customerId":"c1","amount":120}'
```

## Run the all-in-one image
```
docker run -p 8080:8080 \
  -e DB_ORDERS="Host=...;Database=orders;Username=...;SSL Mode=Require" \
  -e DB_PAYMENTS="Host=...;Database=payments;Username=...;SSL Mode=Require" \
  -e DB_INVENTORY="Host=...;Database=inventory;Username=...;SSL Mode=Require" \
  -e DB_NOTIFICATIONS="Host=...;Database=notifications;Username=...;SSL Mode=Require" \
  -e DB_PASSWORD="..." \
  ghcr.io/anas379110/event-driven-order-processing:latest
```
The image runs all four services and the gateway on one container with the **Postgres-backed event transport** (`Shared/PostgresTransport`): a polled `bus_events` table with consumer-group cursors, at-least-once, the same publish/poll/ack contract as the Kafka transport. Kafka is not embedded in this image: real Kafka (KRaft single broker) was deployed first and provably exceeded the free host's 512MB container, with repeated `java.lang.OutOfMemoryError` in the KRaft quorum controller (deploy logs, Dec 9 2026). The services are transport-agnostic behind `IEventTransport`; whenever `KAFKA_BOOTSTRAP_SERVERS` is set they use the Kafka-native transport instead (docker-compose locally, Kubernetes in `k8s/`). The gateway listens on `$PORT`. `DB_PASSWORD` is a separate env var on purpose: it is appended to each connection string at startup so the secret never sits inside config values. The four services share one bus database for events (`EVENT_BUS_URL`, defaulting to the notifications database).

## Live deployment (verified Dec 9, 2026)
Production: https://event-driven-order-processing-dd7ab.containers.snapdeploy.app/ on SnapDeploy's free tier (one 512MB container running the all-in-one image, four Neon serverless Postgres databases). The free tier sleeps after ~15 minutes idle; the first visit wakes it in about 60-90 seconds.

Verified live on Dec 9, 2026 against the production URL:
- `GET /health` returns all five components ok (gateway, order, payment, inventory, notification).
- Happy path: `POST /orders` (2 x SKU-RED, total 500) moved `InventoryReserving` to `Confirmed` in about 8 seconds; stock for SKU-RED dropped from 100 free to 98 free (2 reserved); a notification `order-confirmed` was recorded.
- Compensation path: an order for an unstocked SKU moved to `Cancelled` with reason `inventory unavailable; payment refunded`, and its `order-cancelled` notification was recorded.
- Decline path: an order over the payment ceiling (25000) moved to `Cancelled` with reason `payment failed: amount 25000 exceeds ceiling 10000`, with its `order-cancelled` notification.

Try it: `curl https://event-driven-order-processing-dd7ab.containers.snapdeploy.app/health` (after the wake page clears on a sleeping container), then `POST /orders` with `{"customerId":"c1","items":[{"sku":"SKU-RED","quantity":1,"unitPrice":250}]}` and poll `GET /orders/{id}`.

## Kubernetes (deploy-ready manifests)
`k8s/` holds a Kafka StatefulSet, one Deployment per service, KEDA ScaledObjects that autoscale consumers on Kafka lag, and a kustomization entrypoint. These manifests are deploy-ready and documented as such; the free-tier production deployment uses the all-in-one image above, so the K8s path is provided for clusters, not claimed as the live setup.

## Role
Backend Developer: design and build backend services and APIs, manage databases and caching, implement authentication and security, and optimize performance.

## Technologies used
C#, ASP.NET Core, Apache Kafka, PostgreSQL, Docker, Kubernetes, KEDA, Saga Pattern

Details in [TECHSTACK.md](./TECHSTACK.md).
