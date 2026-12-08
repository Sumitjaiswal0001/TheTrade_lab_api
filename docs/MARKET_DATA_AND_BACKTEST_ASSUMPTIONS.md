# MyTradeLab — Market Data & Backtest Assumptions

---

## 1. Supported Asset Classes & Free-First Ingestion

| Asset Class | Primary Symbols | Primary Free Ingestion Source | Fallback / Local Source |
| :--- | :--- | :--- | :--- |
| **Precious Metals** | `XAUUSD` (Gold), `XAGUSD` (Silver) | MetaTrader 5 Local Terminal (Read-only IPC) | Free public gold REST tick streams / CSV |
| **Cryptocurrency** | `BTCUSD`, `ETHUSD`, `SOLUSD` | Free Binance / Coinbase public WebSocket & REST | Yahoo Finance historical CSV |
| **Forex Majors** | `EURUSD`, `GBPUSD`, `USDJPY` | MetaTrader 5 Local Terminal (Read-only IPC) | Historical CSV import (MT4/MT5/cTrader format) |

---

## 2. Ingestion Mechanics & Rate Limits

1. **MetaTrader 5 Local Terminal Synchronization:**
   - Communication via a local Python/MQL5 zero-brokerage bridge (IPC socket or file polling).
   - Zero execution privilege; only calls `CopyRates`, `CopyTicks`, `AccountInfoDouble`, and `HistoryDealsGet`.
   - Polling frequency: 1 Hz to 5 Hz for live ticks; bar history requested on startup and timeframe switch.

2. **Public REST / WebSocket Feeds:**
   - Zero mandatory API keys or credit card registration.
   - Public Binance endpoints (no auth required for market depth and ticker bars).
   - Rate limit guard: Built-in exponential backoff and local cache to avoid IP blacklisting.

---

## 3. Backtest & Simulation Model Assumptions

1. **Slippage & Commission Simulation:**
   - Raw Spread model: 0.1 pip base spread on EURUSD + $6.00 round-turn commission per standard lot.
   - Gold (`XAUUSD`): Fixed 15-25 cent spread assumption for backtesting.
2. **Execution Reality:**
   - Simulated orders are logged strictly to the database ledger for risk analysis.
   - Execution fills are simulated on historical bar close or tick match without routing to any real broker.
