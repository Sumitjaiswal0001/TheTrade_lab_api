# MyTradeLab — Testing & Acceptance Specification

---

## 1. Testing Strategy

The platform adheres to a strict multi-tier verification strategy:
1. **Unit Tests:** Fast, isolated tests for mathematical calculations (R-Multiple, Win Rate, Daily Drawdown, Trailing High-Water Mark breach logic) and backend health service response.
2. **Integration Tests:** Verifying API endpoints, error handling middleware, and payload validation.
3. **Frontend Component Tests:** Verifying standalone Angular components, design token rendering, and form validation.

---

## 2. Acceptance Criteria by Subsystem

### A. Backend Health & Readiness
- Endpoint `GET /api/health` must return `HTTP 200 OK`.
- Payload must include:
  ```json
  {
    "status": "Healthy",
    "application": "MyTradeLab",
    "version": "1.0.0",
    "environment": "Development",
    "tradingExecution": "Prohibited (Analytical Mode Only)"
  }
  ```

### B. Risk Engine Acceptance
- **Daily Loss Calculation:** Given an initial daily baseline of $100,000 and equity of $94,500, a 5% limit must trigger `IsDailyDrawdownBreached = true`.
- **Trailing High-Water Mark Drawdown:** Given a historical peak equity of $110,000 and current equity of $103,000, trailing drawdown must compute as $7,000 (6.36%). If maximum overall loss limit is 6.00%, `IsOverallDrawdownBreached` must be `true`.
- **R-Multiple Formula:** A trade with Open = 2700, SL = 2690, Close = 2730 must yield exactly $+3.00R$. If StopLoss is undefined or 0, R-Multiple must safely return 0.00 without throwing an exception.

---

## 3. Automated Test Execution Commands

```powershell
# Run backend test suite
dotnet test tests/MyTradeLab.Api.Tests/MyTradeLab.Api.Tests.csproj --logger "console;verbosity=normal"

# Run frontend tests
npm --prefix src/frontend test -- --watch=false
```
