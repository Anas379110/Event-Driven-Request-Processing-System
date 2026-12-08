# All-in-one container: real Kafka (KRaft, single broker) + the four domain
# services + the API gateway, supervised in one container. This is the free-host
# deployment shape (one container, services talk to Kafka over localhost).
# Local full-system development uses docker-compose.yml instead.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN for s in OrderService PaymentService InventoryService NotificationService ApiGateway; do \
      dotnet publish src/$s/$s.csproj -c Release -o /out/$s \
        -p:PublishSingleFile=true -p:PublishTrimmed=false -p:PublishReadyToRun=true \
        --self-contained false || exit 1; \
    done

FROM mcr.microsoft.com/dotnet/aspnet:8.0
RUN apt-get update && apt-get install -y --no-install-recommends openjdk-17-jre-headless curl procps \
    && rm -rf /var/lib/apt/lists/* \
    && curl -fsSL https://archive.apache.org/dist/kafka/3.8.0/kafka_2.13-3.8.0.tgz -o /tmp/kafka.tgz \
    && tar -xzf /tmp/kafka.tgz -C /opt && mv /opt/kafka_2.13-3.8.0 /opt/kafka && rm /tmp/kafka.tgz
WORKDIR /app
COPY --from=build /out /app
COPY deploy/all-in-one/start.sh /app/start.sh
RUN chmod +x /app/start.sh
ENV PORT=8080
EXPOSE 8080
ENTRYPOINT ["/app/start.sh"]
