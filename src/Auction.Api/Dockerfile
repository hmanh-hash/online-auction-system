# Build context: thư mục gốc của repository
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY src/Auction.Contracts/Auction.Contracts.csproj src/Auction.Contracts/
COPY src/Auction.Api/Auction.Api.csproj src/Auction.Api/
RUN dotnet restore src/Auction.Api/Auction.Api.csproj
COPY src/Auction.Contracts/ src/Auction.Contracts/
COPY src/Auction.Api/ src/Auction.Api/
RUN dotnet publish src/Auction.Api/Auction.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:5000
EXPOSE 5000
ENTRYPOINT ["dotnet", "Auction.Api.dll"]
