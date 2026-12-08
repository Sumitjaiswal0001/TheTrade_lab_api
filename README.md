# MyTradeLab — Quantitative Workstation & Funded Account Risk Engine

> **Analytical & Journaling Station:** Live broker order routing and execution are strictly **prohibited**. MyTradeLab is engineered exclusively for trade journaling, risk compliance, technical charting, and quant analytics.

---

## 1. Overview
**MyTradeLab** is a local-first trading analytics workstation designed for quantitative analysts, retail traders, and funded prop-firm traders (e.g., FTMO, Topstep, FundedNext).

### Core Features
- **Trading Journal & Performance Analytics:** Real-time P&L tracking, R-Multiple calculation, expectancy metrics, session breakdowns (London, NY, Asian), and psychological emotion tagging.
- **Funded Account Risk Compliance:** Real-time High-Water Mark (HWM) trailing drawdown monitoring, daily loss limit enforcement, lot-size limits, and breach alerts.
- **Midnight Quant Design System:** Institutional dark terminal interface built with custom design tokens, accessible contrast, and tabular typography (`JetBrains Mono`).
- **Interactive Multi-Timeframe Charting:** Professional candlestick charting (TradingView Lightweight Charts) with custom drawing tools and indicator overlays.
- **Local AI Trade Coach:** Automated trade review and psychological habit auditing powered locally by Ollama on CPU/RAM with zero mandatory paid cloud APIs.
- **Market Data Feeds:** Read-only local MT5 bridge synchronization for Forex and Metals, alongside free public connectors for Crypto (`BTCUSD`, `ETHUSD`).

---

## 2. Repository Structure
```text
MyTradeLab/
├── src/
│   ├── backend/                 # ASP.NET Core Web API (.NET 8 LTS)
│   │   ├── MyTradeLab.Api/      # Controllers, health check, middleware
│   │   ├── MyTradeLab.Domain/   # Entities, value objects, risk invariants
│   │   └── MyTradeLab.Infra/    # Data access & external feed abstractions
│   └── frontend/                # Angular Standalone Architecture (Midnight Quant)
│       └── src/
│           ├── app/             # Standalone components, services, models
│           └── styles.scss      # Centralized Midnight Quant design tokens
├── docs/                        # Architecture, requirements, and security specs
│   ├── ARCHITECTURE.md
│   ├── REQUIREMENTS_AND_DECISIONS.md
│   ├── SECURITY_CHECKLIST.md
│   ├── TESTING_AND_ACCEPTANCE.md
│   └── MARKET_DATA_AND_BACKTEST_ASSUMPTIONS.md
├── tests/                       # Automated unit & integration tests
│   └── MyTradeLab.Api.Tests/    # Backend health and domain calculation tests
├── scripts/                     # SQL Server deployment scripts
├── .angular/                    # Preserved legacy Angular 16 application
├── api/                         # Preserved legacy ASP.NET Web API 2 solution
└── .gitignore                   # Dual-stack build and secret ignore rules
```

---

## 3. Technology Stack & Runtimes
- **Backend:** ASP.NET Core Web API on .NET 8 LTS (`net8.0`, C# 12)
- **Frontend:** Angular 22 standalone component architecture (TypeScript, SCSS)
- **Database:** Microsoft SQL Server on `.\SQLEXPRESS01` (Catalog: `MyTradeLab`)
- **Node.js:** `v24.16.0` | **npm:** `11.13.0` | **Angular CLI:** `22.0.1`
- **Security:** Strict separation of environment secrets, zero hardcoded credentials, read-only analytical mode.

---

## 4. Getting Started

### Backend (.NET 8 Web API)
```powershell
cd src/backend/MyTradeLab.Api
dotnet restore
dotnet build
dotnet run
# Health endpoint: http://localhost:5050/api/health
```

### Frontend (Angular Standalone)
```powershell
cd src/frontend
npm install
npm start
# Workstation: http://localhost:4200
```

### Running Tests
```powershell
dotnet test tests/MyTradeLab.Api.Tests/MyTradeLab.Api.Tests.csproj
```
