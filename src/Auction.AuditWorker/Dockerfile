# Build context: thư mục gốc của repository
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Auction.Contracts/Auction.Contracts.csproj src/Auction.Contracts/
COPY src/Auction.AuditWorker/Auction.AuditWorker.csproj src/Auction.AuditWorker/
RUN dotnet restore src/Auction.AuditWorker/Auction.AuditWorker.csproj
COPY src/Auction.Contracts/ src/Auction.Contracts/
COPY src/Auction.AuditWorker/ src/Auction.AuditWorker/
RUN dotnet publish src/Auction.AuditWorker/Auction.AuditWorker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:8.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "Auction.AuditWorker.dll"]
