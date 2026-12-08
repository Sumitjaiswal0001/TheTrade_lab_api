# MyTradeLab — Comprehensive Architecture & Requirements Specification for AI Review

> **Prompt for Reviewer (e.g., ChatGPT / Claude / Senior Trading Systems Architect):**
> "Act as a Principal Financial Systems Architect and Quant Trading Engineer. Please critically review the following architecture, business rules, database schema, and technical stack for **MyTradeLab** — an enterprise-grade, local-first Trading Journal, Risk Management, Charting, and Funded Account Compliance platform. Identify architectural risks, calculation flaws, missing requirements, data integrity bottlenecks, and optimization recommendations."

---

## 1. Executive Summary & Vision

**MyTradeLab** is a self-hosted, high-performance trading analytics platform engineered for retail traders, prop-firm funded traders, and quantitative analysts. It centralizes trade journaling, multi-account risk compliance (e.g., FTMO, Topstep rules), technical charting, and AI-driven behavioral trading analytics.

### Non-Negotiable Core Invariants
1. **Zero Execution Policy (Hard Rule):** The system is **read-only and analytical**. It is strictly prohibited from placing live broker orders, routing transactions, or calling broker execution methods (`OrderSend`, `TradeRequest`, etc.).
2. **Free-First & Local-First:** No mandatory recurring cloud subscriptions or paid external APIs. All core operations function fully on the user's local machine.
3. **Local AI Only:** Quantized Open-Source LLMs (via Ollama on CPU/RAM) for automated trade journaling analysis, emotional bias detection, and performance review.
4. **Data Isolation & Security:** All client-server communication uses AES-128-CBC encryption with unique application keys. Absolute isolation between user databases on the local SQL Server instance.

---

## 2. System Architecture & Tech Stack

```
┌────────────────────────────────────────────────────────┐
│               Frontend: Angular 16 (SPA)              │
│  - TypeScript 5, Angular Material, Bootstrap 5         │
│  - CryptoJS (AES-128-CBC PKCS7 Payload Encryption)     │
│  - TradingView Lightweight Charts / Canvas Indicators   │
└──────────────────────────▲─────────────────────────────┘
                           │ Encrypted JSON over HTTP
                           ▼
┌────────────────────────────────────────────────────────┐
│           Backend API: ASP.NET Web API 2               │
│  - .NET Framework 4.7.2 / C# 7.3 (Roslyn VS2019)       │
│  - Dual DbContext: MamtaNetralay (RBAC) + MyTradeLab    │
│  - Decryption / Encryption Middleware Filter           │
│  - Real-time Drawdown & Breach Detection Engine        │
└──────────────────────────▲─────────────────────────────┘
                           │ SQL Server ADO.NET / EF6
                           ▼
┌────────────────────────────────────────────────────────┐
│      Database: Microsoft SQL Server (.\SQLEXPRESS01)   │
│  - Catalog: MyTradeLab (22 Relational Tables)           │
│  - RBAC, Audit Logs, Trade Records, Prop Firm Rules    │
└────────────────────────────────────────────────────────┘
```

### Component Details
| Tier | Technology | Rationale & Specifications |
| :--- | :--- | :--- |
| **Frontend** | Angular 16 + TypeScript | Component-driven SPA with lazy routing, reactive forms, Angular Material, and AES crypto interception. |
| **Backend** | ASP.NET Web API 2 (.NET 4.7.2) | Enterprise C# API with legacy binary protocol compatibility, high throughput, and robust validation. |
| **Database** | SQL Server (`.\SQLEXPRESS01`) | High-speed relational engine with ACID compliance for trade ledgers and tick data. |
| **Charting Engine** | Lightweight Charts (TradingView OSS) | Canvas/WebGL rendering capable of 100,000+ candles with zero UI stutter, candlestick/line/bar views. |
| **Market Feeds** | MT5 Python/MQL5 Bridge + Free Public APIs | Local MetaTrader 5 terminal polling for FX/Metals, Yahoo Finance / Binance free endpoints for Crypto/Indices. |
| **Local AI** | Ollama (Llama 3 / Mistral 7B Q4) | Quantized GGUF inference running locally on AMD Ryzen 5 5500U CPU + 16GB RAM. |

---

## 3. Communication Protocol & Security

All communication between the Angular UI and ASP.NET Web API follows an encrypted envelope protocol:

1. **Header Validation:** Every HTTP request must pass `AppKey: 52F4785C-7EE7-426E-A1AE-C2300972E70A`, validated against the `App` table.
2. **Payload Encryption:**
   - Algorithm: **AES-128-CBC**
   - Padding: **PKCS7**
   - Secret Key: `4124745874587458` (UTF-8 bytes)
   - Initialization Vector (IV): `4124745874587458` (UTF-8 bytes)
   - Request Body: `{"request": "<Base64-Encrypted-JSON>"}`
   - Response Body: Dynamic `ExpandoObject` encrypted in the same format or decrypted transparently via interceptors.

---

## 4. Database Schema Specification (Key Entities)

### `TradingAccount`
Stores user-managed accounts across brokers (MT5, cTrader, prop firms).
- `AccountId` (INT, PK, Identity)
- `StaffLoginId` (INT, FK -> StaffLogin)
- `AccountName` (NVARCHAR(100))
- `BrokerName` (NVARCHAR(100))
- `AccountNumber` (NVARCHAR(50))
- `ServerName` (NVARCHAR(100))
- `AccountType` (NVARCHAR(50)) — *'Demo', 'Live', 'Funded_Evaluation', 'Funded_Master'*
- `InitialBalance` (DECIMAL(18,2))
- `CurrentBalance` (DECIMAL(18,2))
- `CurrentEquity` (DECIMAL(18,2))
- `Currency` (NVARCHAR(10)) — e.g. `'USD', 'EUR', 'INR'`
- `Status` (TINYINT)

### `Trade`
Immutable journal record of every executed trade imported via CSV or MT5 sync.
- `TradeId` (INT, PK, Identity)
- `AccountId` (INT, FK -> TradingAccount)
- `Symbol` (NVARCHAR(50)) — e.g., `'XAUUSD', 'BTCUSD', 'EURUSD'`
- `TradeType` (NVARCHAR(10)) — *'BUY' or 'SELL'*
- `LotSize` (DECIMAL(18,4))
- `OpenPrice` (DECIMAL(18,5))
- `ClosePrice` (DECIMAL(18,5), Nullable)
- `StopLoss` (DECIMAL(18,5), Nullable)
- `TakeProfit` (DECIMAL(18,5), Nullable)
- `Commission` (DECIMAL(18,2))
- `Swap` (DECIMAL(18,2))
- `NetProfit` (DECIMAL(18,2))
- `RMultiple` (DECIMAL(18,2)) — Calculated automatically: `NetProfit / InitialRisk`
- `OpenTime` (DATETIME)
- `CloseTime` (DATETIME, Nullable)
- `Strategy` (NVARCHAR(100))
- `Session` (NVARCHAR(50)) — *'Asian', 'London', 'NY'*
- `Emotion` (NVARCHAR(50)) — *'Disciplined', 'FOMO', 'Revenge', 'Hesitant'*
- `Notes` (NVARCHAR(MAX))
- `Status` (TINYINT)

### `AccountRule` (Funded-Account Risk Engine)
Enforces prop-firm risk parameters and detects real-time rule breaches.
- `RuleId` (INT, PK, Identity)
- `AccountId` (INT, FK -> TradingAccount)
- `RuleName` (NVARCHAR(100))
- `MaxDailyLossLimit` (DECIMAL(18,2))
- `MaxOverallLossLimit` (DECIMAL(18,2))
- `ProfitTarget` (DECIMAL(18,2), Nullable)
- `TrailingDrawdown` (BIT)
- `MaxLotSize` (DECIMAL(18,4), Nullable)
- `TradingPermittedOnNews` (BIT)
- `Status` (TINYINT)

---

## 5. Core Business Logic & Algorithms

### A. R-Multiple Calculation
For every trade where Stop Loss is provided:
$$\text{Initial Risk Amount} = |\text{OpenPrice} - \text{StopLoss}| \times \text{ContractSize} \times \text{LotSize}$$
$$\text{R-Multiple} = \frac{\text{NetProfit}}{\text{Initial Risk Amount}}$$
*Fallback:* If `StopLoss` is null or zero, R-Multiple defaults to 0.00 until manual user review.

### B. Real-Time Prop-Firm Drawdown & Breach Detection
1. **Daily Loss Check:**
   $$\text{Today's Closed PnL} = \sum_{\text{CloseTime} \ge \text{TodayStart}} \text{NetProfit}$$
   $$\text{Today's Drawdown} = \text{InitialBalance}_{\text{DayStart}} - (\text{CurrentBalance} + \text{FloatingPnL})$$
   $$\text{Daily Breach} = \text{Today's Drawdown} \ge \text{MaxDailyLossLimit}$$
2. **Trailing Max Drawdown Check:**
   $$\text{High-Water Mark (HWM)} = \max(\text{Historical Peak Equity})$$
   $$\text{Max Trailing Drawdown} = \text{HWM} - \text{Current Equity}$$
   $$\text{Account Breach} = \text{Max Trailing Drawdown} \ge \text{MaxOverallLossLimit}$$
3. **Breach Action:** When breach is flagged:
   - Sets `IsBreached = true` in API response.
   - Angular UI triggers visual modal warnings and audio chime alerts.
   - Prevents journal logging of further simulated risks.

---

## 6. Phased Implementation Roadmap

- **Phase 1: Foundations & Core Journal (COMPLETED & VERIFIED)**
  - SQL Server `MyTradeLab` database schema and seed data deployed on `.\SQLEXPRESS01`.
  - ASP.NET Web API 2 dual-context EF6 backend compiling with 0 errors.
  - Angular 16 UI with Trading Accounts, Journal, and Risk Rule screens compiling cleanly.
  - AES-128-CBC encryption pipeline verified.
- **Phase 2: TradingView Charting Engine & Multi-Timeframe Canvas**
  - Integrate TradingView Lightweight Charts library into Angular.
  - Support Candlestick, OHLC, Bar, and Line charts.
  - Multi-timeframe bar aggregation (M1, M5, M15, H1, H4, D1).
  - Overlay user's past journaled trades (Buy/Sell arrows, SL, TP lines) directly on the chart.
- **Phase 3: Market Data Feeds & MT5 ZeroMQ Synchronization**
  - Python/MQL5 read-only bridge to fetch real-time ticks and candle history from local MT5 terminal.
  - Free fallback connectors for Gold (`XAUUSD`), Bitcoin (`BTCUSD`), and Ethereum (`ETHUSD`).
  - Historical CSV bulk trade importer (MT4, MT5, cTrader formats).
- **Phase 4: Quantitative Analytics & Performance Dashboard**
  - Profit Factor, Expectancy, Sharpe Ratio, Win/Loss Streak metrics.
  - Cumulative equity curve and interactive drawdown waterfall charts.
  - Tag & strategy breakdown (PnL by session, day of week, asset class).
- **Phase 5: Local AI Trade Coach (Ollama)**
  - Local LLM prompt engineering for emotional review (identifying revenge trading, overleveraging, premature exits).
  - Automated weekly trading journal summary generation.

---

## 7. Targeted Review Questions for ChatGPT

1. **Drawdown Calculation Edge Cases:** In prop firm rules (e.g., FTMO vs. Apex Trader Funding), does trailing drawdown trail based on intraday unrealized high equity or end-of-day closed balance? How should our schema accommodate both models dynamically?
2. **High-Frequency Market Data Storage:** For multi-timeframe charting and backtesting, is SQL Server standard row-store sufficient for 1-minute historical bars (e.g., 5-10 million rows), or should we implement partitioned tables, Columnstore indexes, or a local DuckDB / SQLite time-series sidecar?
3. **Data Feed Resilience:** What is the most robust, completely free strategy to stream Gold (XAUUSD) and Crypto (BTC/ETH) candles locally without hitting rate limits or requiring credit card API keys?
4. **Architectural Weaknesses:** Are there any synchronization or performance pitfalls in using an encrypted envelope pattern over ASP.NET Web API 2 with Angular 16 for high-frequency chart updates?
