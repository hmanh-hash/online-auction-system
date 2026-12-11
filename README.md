# 🔨 Online Auction System – Microservices & Event-Driven (.NET 8)

Hệ thống đấu giá trực tuyến realtime theo kiến trúc **Microservices & Event-Driven**:
**ASP.NET Core 8 · gRPC · RabbitMQ (Topic Exchange) · SignalR Hub độc lập · PostgreSQL/EF Core · Docker Compose**.

---

## 1. Kiến trúc hệ thống

```mermaid
flowchart LR
    UI["WebClient (HTML + Tailwind + SignalR JS)"] -- "REST /api/auctions" --> API
    UI <-- "SignalR /hubs/auction" --> HUB
    API["Auction.Api (REST + gRPC client + RabbitMQ pub + Scheduler)"] -- "gRPC ValidateBid" --> VAL["BidValidation.Service (gRPC server)"]
    API -- "EF Core" --> DB[("PostgreSQL auction_db: Auctions, Bids, AuditLogs, BidHistories")]
    API -- "publish Events" --> EX{{"RabbitMQ exchange auction.events (topic)"}}
    EX -- "queue exclusive (auction.#)" --> HUB["Auction.Hub (SignalR Service)"]
    EX -- "queue durable audit.auction-events" --> AUD["Auction.AuditWorker"]
    AUD -- "EF Core" --> DB
```

| Project | Loại | Cổng | Vai trò |
|---|---|---|---|
| `src/Auction.Contracts` | Class Library | — | `Protos/bid_validation.proto` (sinh code **Client + Server**), `Events/` (`BidAcceptedEvent`, `AuctionEndedEvent`, `AuctionCreatedEvent`, `AuctionStatusChangedEvent`, `EventTopology`, `EventSerializer`) |
| `src/BidValidation.Service` | ASP.NET Core gRPC (HTTP/2) | **5200** | Stateless validate lượt trả giá: trạng thái phiên, `StartTime ≤ now < EndTime`, giá ≥ `CurrentPrice + MinStepPrice` (lượt đầu ≥ `StartingPrice`), người trả giá hợp lệ & không tự nâng giá |
| `src/Auction.Api` | ASP.NET Core Web API | **5100** | REST APIs, gRPC client, RabbitMQ publisher, `AuctionLifecycleWorker` tự mở/đóng phiên, Optimistic Concurrency (`xmin`), `GlobalExceptionHandler` |
| `src/Auction.Hub` | ASP.NET Core Web App | **5400** | Dịch vụ SignalR độc lập (`/hubs/auction`), lắng nghe sự kiện từ RabbitMQ và push realtime về các group `auction-{id}` |
| `src/Auction.AuditWorker` | .NET Worker Service | — | Consumer queue bền vững `audit.auction-events`, ghi `AuditLogs` (`jsonb`) & `BidHistories` idempotent theo `EventId` |
| `src/WebClient` | ASP.NET Core static host | **5300** | Giao diện test realtime (`wwwroot/index.html` + `app.js`, TailwindCSS + `@microsoft/signalr`) |
| `tests/BidValidation.Tests` | xUnit Test Project | — | 16 unit tests cho `BidRules` & `DecimalValue` |

> Tất cả 4 service (`BidValidation.Service`, `Auction.Api`, `Auction.Hub`, `Auction.AuditWorker`) đều có **Project Reference** tới `Auction.Contracts`.

---

## 2. Cách chạy nhanh

### Cách A – Toàn bộ bằng Docker Compose
```powershell
$env:DOCKER_BUILDKIT="0"; $env:COMPOSE_DOCKER_CLI_BUILD="0"
docker compose up -d --build
docker compose ps
```
| Thành phần | URL / Thông tin kết nối |
|---|---|
| WebClient (Realtime UI) | http://localhost:5300 |
| Swagger `Auction.Api` | http://localhost:5100/swagger |
| `Auction.Hub` (SignalR) | http://localhost:5400/hubs/auction |
| gRPC `BidValidation.Service` | `http://localhost:5200` (HTTP/2, có Reflection) |
| RabbitMQ Management UI | http://localhost:15672 (user `guest` / pass `guest`) |
| PostgreSQL | `localhost:5432` (user `postgres` / pass `postgres`, db `auction_db`) |

### Cách B – Chạy hạ tầng Docker, các service chạy trực tiếp bằng `dotnet run`
```powershell
# 1. Chạy PostgreSQL & RabbitMQ
docker compose up -d postgres rabbitmq

# 2. Build & Test Solution
dotnet build OnlineAuctionSystem.sln
dotnet test OnlineAuctionSystem.sln

# 3. Chạy từng service ở các terminal riêng
dotnet run --project src/BidValidation.Service   # :5200
dotnet run --project src/Auction.Api             # :5100
dotnet run --project src/Auction.Hub             # :5400
dotnet run --project src/Auction.AuditWorker
dotnet run --project src/WebClient               # :5300
```

### Unit Tests & EF Migrations
```powershell
dotnet test OnlineAuctionSystem.sln

# Tạo migration mới nếu thay đổi schema (tự động migrate khi chạy)
dotnet tool restore
dotnet ef migrations add <Name> -p src/Auction.Api         -s src/Auction.Api         -o Data/Migrations
dotnet ef migrations add <Name> -p src/Auction.AuditWorker -s src/Auction.AuditWorker -o Data/Migrations
```

---

## 3. REST API (`Auction.Api` – `:5100`) & SignalR (`Auction.Hub` – `:5400`)

| Method | Route | Mô tả | Mã trả về |
|---|---|---|---|
| POST | `/api/auctions` | Tạo phiên đấu giá mới | 201 / 400 |
| GET | `/api/auctions?status=Active` | Danh sách phiên (lọc tuỳ chọn) | 200 |
| GET | `/api/auctions/stats` | Thống kê tổng quan hệ thống | 200 |
| GET | `/api/auctions/{id}` | Chi tiết phiên đấu giá | 200 / 404 |
| POST | `/api/auctions/{id}/bids` | Đặt giá (gRPC validate + `xmin` concurrency) | 201 / 400 / 404 / 409 / 503 |
| GET | `/api/auctions/{id}/bids` | Lịch sử trả giá của phiên | 200 / 404 |
| POST | `/api/auctions/{id}/end` | Kết thúc phiên thủ công | 200 / 404 / 409 |

### SignalR Hub (`http://localhost:5400/hubs/auction`)
| Hướng | Method | Ghi chú |
|---|---|---|
| Client → Server | `JoinAuctionGroup(auctionId)` / `LeaveAuctionGroup(auctionId)` | Tham gia/rời group `auction-{id}` |
| Server → Group | `BidAccepted`, `AuctionEnded` | Push realtime từ RabbitMQ consumer |
| Server → All | `AuctionCreated`, `AuctionUpdated`, `AuctionStatusChanged` | Cập nhật danh sách phiên |

---

## 4. Kiểm thử nhanh (Race condition & Audit DB)

```powershell
# Bắn 20 lượt trả giá đồng thời vào cùng 1 phiên
./scripts/concurrent-bids.ps1 -AuctionId <guid> -Count 20

# Kiểm tra dữ liệu bảng AuditLogs và BidHistories trong PostgreSQL (auction_db)
docker exec -it auction-postgres psql -U postgres -d auction_db -c 'SELECT "EventType", "AuctionId", "CreatedAt" FROM "AuditLogs" ORDER BY "CreatedAt" DESC LIMIT 10;'
```

---

## 5. Cấu trúc thư mục
```
OnlineAuctionSystem.sln
docker-compose.yml
.github/workflows/ci.yml
scripts/concurrent-bids.ps1
src/
├─ Auction.Contracts/           Protos/bid_validation.proto, Events/*
├─ BidValidation.Service/       gRPC Server + BidRules
├─ Auction.Api/                 REST API + EF Core + gRPC Client + RabbitMQ Publisher + Scheduler
├─ Auction.Hub/                 SignalR Hub + RabbitMQ Consumer
├─ Auction.AuditWorker/         RabbitMQ Consumer + AuditDbContext
└─ WebClient/                   TailwindCSS + SignalR JS UI
tests/
└─ BidValidation.Tests/         xUnit tests
```
