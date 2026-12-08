# MyTradeLab — Requirements and Architecture Decisions

## 1. System Identity & Goals
- **Project Name:** MyTradeLab
- **Core Functionality:** Advanced trading journal, real-time market analysis, high-performance charting, backtesting, broker management, and funded-account risk management.
- **Active Backend:** C# ASP.NET Web API 2 in `api/` (`ProjectAPI.sln`, `ProjectAPI`, `Project`).
- **Active Frontend:** Angular 16 SPA in `.angular/` (`sugarandice-ui`).
- **Database Engine:** Microsoft SQL Server (Instance: `.\SQLEXPRESS`, Database: `MyTradeLab`).
- **Target OS:** Windows 11 (AMD Ryzen 5 5500U, 16 GB RAM).

---

## 2. Verified Architectural Protocol & Security Format

### 2.1 API Request & Response Protocol
- **Header Authentication:** Protected requests send `AppKey` header (e.g. `AppKey: 52F4785C-7EE7-426E-A1AE-C2300972E70A`), verified against the `App` table.
- **Payload Encryption:** AES-128 CBC PKCS7 encryption (using shared key/IV `4124745874587458`). Requests are formatted as `{ "request": "<AES Encrypted Base64>" }`.
- **Response Format:** Dynamic `ExpandoObject` / JSON containing entity lists and `Message: "Success"`.
- **Routing Conventions:**
  - Route Prefix: `api/[EntityName]`
  - List/Search: `[HttpPost] api/[EntityName]/[EntityName]List`
  - Create/Update: `[HttpPost] api/[EntityName]/save[EntityName]`
  - Delete: `[HttpPost] api/[EntityName]/delete[EntityName]`

---

## 3. Implemented & Verified Modules

### 3.1 Security & RBAC Module
- **Database Tables:** `App`, `Role`, `StaffLogin`, `StaffLoginRole`, `Menu`, `PageGroup`, `Page`, `RoleMenu`, `LoginLog`, `Staff`, `Department`, `Designation`, `State`, `District`, `City`, `Company`.
- **Verified Endpoints:**
  - `api/StaffLogin/StaffLogin`: Verified with `admin` / `admin@123` -> Success.
  - `api/Role/RoleList`: Verified -> Returns `SuperAdmin`.
  - `api/Menu/MenuList`: Verified -> Loads dynamic navigation hierarchy for Trading Lab & Settings.

### 3.2 Trading Account Module
- **Table:** `TradingAccount` (Broker, AccountNumber, ServerName, AccountType, InitialBalance, CurrentBalance, CurrentEquity, Currency, Status).
- **Controller:** `api/ProjectAPI/Controllers/api/TradingAccountController.cs`.
- **Verified Operations:**
  - `saveTradingAccount`: Creates/updates account -> Verified.
  - `TradingAccountList`: Fetches accounts with active trade counts -> Verified.
  - `deleteTradingAccount`: Safe deletion / deactivation -> Verified.

### 3.3 Trade Journal Module
- **Table:** `Trade` (TradingAccountId, Symbol, TradeType, Volume, OpenPrice, ClosePrice, StopLoss, TakeProfit, OpenTime, CloseTime, Commission, Swap, NetProfit, RMultiple, SetupStrategy, SessionName, Notes, Status).
- **Controller:** `api/ProjectAPI/Controllers/api/TradeController.cs`.
- **Verified Operations:**
  - `saveTrade`: Logs trade, automatically calculates R-Multiple (`(ClosePrice - OpenPrice) / (OpenPrice - StopLoss)`), and updates account balance/equity -> Verified.
  - `TradeList`: Returns trade history, Total PnL, Total Trades, Win Rate, and filtering by account & symbol -> Verified.
  - `deleteTrade`: Deletes trade record -> Verified.

### 3.4 Funded Account Risk Manager Module
- **Table:** `AccountRule` (TradingAccountId, MaxDailyLossPercent, MaxOverallDrawdownPercent, ProfitTargetPercent, DailyStartingEquity, Status).
- **Controller:** `api/ProjectAPI/Controllers/api/AccountRuleController.cs`.
- **Verified Operations:**
  - `saveAccountRule`: Sets risk parameters -> Verified.
  - `AccountRuleList`: Real-time calculation of daily drawdown % and overall drawdown %, with automatic rule breach flag (`IsDailyDrawdownBreached`, `IsOverallDrawdownBreached`) -> Verified.

### 3.5 Angular Frontend Views (`.angular/`)
- **Components Created & Integrated:**
  - `TradingAccountsComponent` ([`trading-accounts`](file:///d:/code/MyTradeLab/.angular/src/app/admin/trading-accounts/)): Account cards, balance/equity overview, add/edit modal.
  - `TradeJournalComponent` ([`trade-journal`](file:///d:/code/MyTradeLab/.angular/src/app/admin/trade-journal/)): Real-time metrics (Total Trades, Win Rate %, Net PnL, Profit Factor), trade log table, add/edit modal with automatic R-multiple calculation.
  - `RiskManagerComponent` ([`risk-manager`](file:///d:/code/MyTradeLab/.angular/src/app/admin/risk-manager/)): Prop firm drawdown monitors, progress bars with warning/breach badges.
- **Service Integration:** Added all corresponding methods to [`app.service.ts`](file:///d:/code/MyTradeLab/.angular/src/app/utils/app.service.ts).
- **Build Verified:** Angular production & development bundle compilation passing with 100% success.
