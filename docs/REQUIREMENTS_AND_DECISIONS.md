# MyTradeLab — Confirmed Requirements & Architectural Decisions

**Document Status:** Approved & Maintained  
**Last Updated:** Phase 1 Project Foundation  

---

## 1. Confirmed Product Invariants

1. **Product Name:** MyTradeLab
2. **Operating Model:** Local-First with free-first operational tier. No mandatory paid cloud subscriptions.
3. **Execution Prohibition:** Live broker execution is strictly prohibited. The system contains no order routing, no `OrderSend` execution APIs, and no ability to place trades on broker accounts.
4. **Backend Stack:** ASP.NET Core Web API targeting `.NET 8 LTS` (`net8.0`).
5. **Frontend Stack:** Angular standalone component architecture using Angular CLI 22 and Node.js 24.
6. **Design System:** Midnight Quant premium financial terminal palette (`#0B0F19` canvas, `#111827` surfaces, `#151C2C` cards, `#00D6A3` positive emerald, `#FF5D73` negative coral, `#3B82F6` interactive blue, `#A78BFA` local AI violet).
7. **Database Target:** Microsoft SQL Server on instance `.\SQLEXPRESS01` with existing database `MyTradeLab`. (Read-only during foundation; no migrations or table changes).
8. **Legacy Code Preservation:** Both legacy directories (`.angular/` and `api/`) are preserved in place alongside the modern architecture.

---

## 2. Core Functional Requirements

### A. Trade Journaling & Ledger
- Record comprehensive trade executions: Symbol, Volume, Open Time, Close Time, Open Price, Close Price, Stop Loss, Take Profit, Commission, Swap, Net Profit.
- Compute dynamic metrics:
  - Automatic R-Multiple: $\text{NetProfit} / \text{InitialRisk}$.
  - Win Rate, Profit Factor, Expectancy, and Average Win/Loss ratio.
  - Tagging: Strategy tag, trading session (London, New York, Asian), emotional mindset (Disciplined, FOMO, Revenge, Hesitant), and trade notes.

### B. Prop-Firm Funded Risk Compliance
- Track multiple trading accounts (Demo, Evaluation, Funded Master, Personal Live).
- Calculate and enforce real-time prop-firm limits:
  - Daily Loss Limit: $\text{Day Start Equity} - \text{Current Equity} \ge \text{MaxDailyLoss}$.
  - Trailing Max Drawdown: $\text{High-Water Mark (HWM)} - \text{Current Equity} \ge \text{MaxOverallLoss}$.
- Generate immediate visual and audio breach warnings when thresholds are approached (70%) or breached (100%).

### C. Technical Charting
- Integrate TradingView Lightweight Charts for high-speed candlestick, OHLC, and line rendering.
- Support multi-timeframe aggregation (M1, M5, M15, H1, H4, D1).
- Overlay executed trades directly onto historical charts (Buy/Sell arrows, SL, TP).

### D. Local AI Trade Coach
- Local inference via Ollama (GGUF quantized models like Llama 3 / Mistral 7B) on CPU/RAM.
- Perform automated psychological audit of trading journals to detect revenge trading, overleveraging, and session performance skews.

---

## 3. Decision Log

| Date | Topic | Decision | Status |
| :--- | :--- | :--- | :--- |
| 2026-10-28 | Backend Framework | Adopt .NET 8 LTS as the installed, verified runtime. | Confirmed |
| 2026-10-28 | Database Instance | Confirmed target instance `.\SQLEXPRESS01` and catalog `MyTradeLab`. | Confirmed |
| 2026-10-28 | Database Scaffolding | Prohibited from altering or migrating SQL Server during Phase 1. | Confirmed |
| 2026-10-28 | Legacy Code Handling | User confirmed "NO" to deletion; preserve `.angular` and `api`. | Confirmed |
| 2026-10-28 | Backup Protocol | Full workspace backup created and SHA-256 verified at `D:\MyTradeLab_Backups\backup_20261028_StageB`. | Verified |
| 2026-10-28 | Design System | Adopted Midnight Quant financial terminal design tokens. | Confirmed |
