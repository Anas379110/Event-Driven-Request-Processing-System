# All-in-one container: the four domain services + the API gateway, supervised
# in one container, using the Postgres-backed event transport (Shared/PostgresTransport).
# Why not Kafka here: real Kafka (KRaft) was tried first and provably exceeded
# the free host's 512MB container (repeated java.lang.OutOfMemoryError in the
# quorum controller, deploy logs Dec 9, 2026). The services keep the same
# publish/poll/ack contract via IEventTransport; the Kafka-native transport is
# still the default whenever KAFKA_BOOTSTRAP_SERVERS is set (docker-compose,
# Kubernetes with KEDA).
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN for s in OrderService PaymentService InventoryService NotificationService ApiGateway; do \
      dotnet publish src/$s/$s.csproj -c Release -o /out/$s \
        -p:PublishSingleFile=true -p:PublishTrimmed=false -p:PublishReadyToRun=true \
        --self-contained false || exit 1; \
    done

FROM mcr.microsoft.com/dotnet/aspnet:8.0
RUN apt-get update && apt-get install -y --no-install-recommends curl procps \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out /app
COPY deploy/all-in-one/start.sh /app/start.sh
RUN chmod +x /app/start.sh
ENV PORT=8080
EXPOSE 8080
ENTRYPOINT ["/app/start.sh"]
