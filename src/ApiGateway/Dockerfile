FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/ApiGateway/ApiGateway.csproj && \
    dotnet publish src/ApiGateway/ApiGateway.csproj -c Release -o /out --no-restore -p:PublishTrimmed=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080}
ENTRYPOINT ["dotnet", "ApiGateway.dll"]
