FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/InventoryService/InventoryService.csproj && \
    dotnet publish src/InventoryService/InventoryService.csproj -c Release -o /out --no-restore -p:PublishTrimmed=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080}
ENTRYPOINT ["dotnet", "InventoryService.dll"]
