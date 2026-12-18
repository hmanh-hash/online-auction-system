# Build context: thư mục gốc của repository
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Auction.Contracts/Auction.Contracts.csproj src/Auction.Contracts/
COPY src/Auction.Hub/Auction.Hub.csproj src/Auction.Hub/
RUN dotnet restore src/Auction.Hub/Auction.Hub.csproj
COPY src/Auction.Contracts/ src/Auction.Contracts/
COPY src/Auction.Hub/ src/Auction.Hub/
RUN dotnet publish src/Auction.Hub/Auction.Hub.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:5002
EXPOSE 5002
ENTRYPOINT ["dotnet", "Auction.Hub.dll"]
