# MyTradeLab — System Architecture Specification

---

## 1. High-Level Architecture Overview

MyTradeLab utilizes a decoupled, client-server local architecture designed for sub-millisecond calculation speeds, robust data integrity, and strict isolation:

```
┌────────────────────────────────────────────────────────┐
│               Frontend: Angular 22 (SPA)              │
│  - Standalone Component Architecture                   │
│  - Midnight Quant Design Token Engine                  │
│  - Lightweight Charts (TradingView) Canvas Engine      │
│  - Local State Management & Reactive Forms             │
└──────────────────────────▲─────────────────────────────┘
                           │ HTTP / JSON REST
                           ▼
┌────────────────────────────────────────────────────────┐
│           Backend API: ASP.NET Core Web API            │
│  - .NET 8 LTS (C# 12, Nullable Reference Types)        │
│  - Clean Modular Structure (Api, Domain, Infra)        │
│  - Real-Time Risk Compliance & Drawdown Engine         │
│  - Read-Only MT5 & Free Public Data Connectors         │
│  - Execution Invariant Guard (Zero Live Orders)        │
└──────────────────────────▲─────────────────────────────┘
                           │ ADO.NET / EF Core
                           ▼
┌────────────────────────────────────────────────────────┐
│      Database: Microsoft SQL Server (.\SQLEXPRESS01)   │
│  - Catalog: MyTradeLab (22 Relational Tables)           │
│  - Trade Journal, Accounts, Prop Firm Rules, RBAC      │
└────────────────────────────────────────────────────────┘
```

---

## 2. Layered Backend Design (`src/backend`)

The backend follows Clean Architecture principles without overengineering:

1. **`MyTradeLab.Domain` (Core Business Logic):**
   - Independent of external frameworks and databases.
   - Encapsulates risk calculation rules, R-Multiple arithmetic, and drawdown breach checks.
   - Enforces the **Zero Execution Invariant** via `ExecutionGuard`.

2. **`MyTradeLab.Infra` (Infrastructure & Adapters):**
   - Manages persistence abstractions, SQL Server data access, and configuration loading.
   - Houses read-only MT5 local file/socket bridges and public market data connectors.

3. **`MyTradeLab.Api` (Presentation & Endpoints):**
   - RESTful controllers, minimal API route registrations, and Swagger/OpenAPI documentation.
   - Health endpoints (`/api/health`) reporting system status, version, and execution restrictions.
   - CORS, rate-limiting, and error-handling middleware.

---

## 3. Frontend Architecture (`src/frontend`)

- **Angular 22 Standalone:** Standalone components, modern signals, and functional route guards.
- **Midnight Quant Design Tokens:** Centralized CSS variables in `src/styles.scss` for surfaces, high-contrast borders, typography, and glowing semantic accents.
- **Tabular Financial Typography:** Numbers are formatted with `font-variant-numeric: tabular-nums` and monospace styling for jitter-free real-time rendering.

---

## 4. Port & Service Allocation (Side-by-Side Coexistence)

| Service | Protocol | Host / Port |
| :--- | :--- | :--- |
| **New Backend API** | HTTP/HTTPS | `http://localhost:5050` / `https://localhost:5051` |
| **New Frontend UI** | HTTP | `http://localhost:4200` |
| **Legacy Web API 2** | HTTP | IIS Express (`https://localhost:44302/`) |
| **SQL Server** | TCP/Named Pipes | `.\SQLEXPRESS01` (Catalog: `MyTradeLab`) |
