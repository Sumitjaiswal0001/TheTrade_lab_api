# MyTradeLab — Phase 1B.2 Step 2 Remediation
## Corrected Ownership and Tenant Model Architecture Report

- **Document Version:** 2.0 (Corrected Schema Alignment)
- **Target Entities:** `dbo.Strategy`, `dbo.TradingAccount`, `dbo.Trade`, `dbo.StaffLogin`, `dbo.StaffLoginRole`, `dbo.Role`
- **Subsystem:** AI Strategy Guardian (Phase 1B.2 Step 2)
- **Author:** Architecture & Security Audit Remediation

---

## 1. Concrete Database Schema Inspection

Inspection of the actual C# Entity Framework entity definitions in `Project/` reveals the exact relational structure:

### 1.1 `Strategy.cs`
```csharp
[Table("Strategy")]
public partial class Strategy
{
    [Key]
    public int StrategyId { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public string Timeframe { get; set; }
    public byte Status { get; set; } = 1;
    public Nullable<int> CreatedBy { get; set; } // FK -> StaffLogin.StaffLoginId
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;
    public Nullable<int> UpdatedBy { get; set; }
    public Nullable<DateTime> UpdatedDate { get; set; }
    public Nullable<int> ActiveVersionId { get; set; } // FK -> StrategyVersion

    [ForeignKey("ActiveVersionId")]
    public virtual StrategyVersion ActiveVersion { get; set; }
    public virtual ICollection<Trade> Trades { get; set; }
    public virtual ICollection<StrategyVersion> Versions { get; set; }
}
```
**Key Finding:** `Strategy` has **NO** `TradingAccountId` column. Strategies do NOT belong to individual trading accounts.

---

### 1.2 `TradingAccount.cs`
```csharp
[Table("TradingAccount")]
public partial class TradingAccount
{
    [Key]
    public int TradingAccountId { get; set; }
    public string AccountName { get; set; }
    public string Broker { get; set; }
    public string AccountNumber { get; set; }
    public byte Status { get; set; }
    public Nullable<int> CreatedBy { get; set; } // FK -> StaffLogin.StaffLoginId
    public Nullable<System.DateTime> CreatedDate { get; set; }

    public virtual ICollection<Trade> Trades { get; set; }
    public virtual ICollection<AccountRule> AccountRules { get; set; }
}
```
**Key Finding:** `TradingAccount` has **NO** `StaffLoginId` property; the user ownership is tracked strictly via `CreatedBy`. Furthermore, `TradingAccount` has **NO** reference or navigation property to `Strategy`.

---

### 1.3 `Trade.cs` (Intersection Entity)
```csharp
[Table("Trade")]
public partial class Trade
{
    [Key]
    public int TradeId { get; set; }
    public int TradingAccountId { get; set; } // FK -> TradingAccount.TradingAccountId
    public Nullable<int> StrategyId { get; set; } // FK -> Strategy.StrategyId
    public string Symbol { get; set; }
    public byte TradeType { get; set; }
    ...
}
```
**Key Finding:** `Trade` is the intersection where a `TradingAccount` and a `Strategy` meet during historical fill logging or execution.

---

## 2. Three Distinct Architectural Tiers

To eliminate ambiguity, MyTradeLab's architecture must strictly distinguish three separate tiers:

```
+-----------------------------------------------------------------------------+
| TIER 1: USER-LEVEL TENANT OWNERSHIP (Current Schema)                        |
|                                                                             |
|   dbo.StaffLogin (StaffLoginId)                                             |
|        |                                                                    |
|        +------> dbo.Strategy (CreatedBy = StaffLoginId)                     |
|        |             |                                                      |
|        |             +---> dbo.StrategyVersion (CreatedBy = StaffLoginId)   |
|        |                                                                    |
|        +------> dbo.TradingAccount (CreatedBy = StaffLoginId)               |
+-----------------------------------------------------------------------------+

+-----------------------------------------------------------------------------+
| TIER 2: TRADING-ACCOUNT BROKER ISOLATION (Current Schema)                   |
|                                                                             |
|   dbo.TradingAccount (TradingAccountId)                                     |
|        |                                                                    |
|        +------> dbo.AccountRule (Risk limits per broker account)            |
|        +------> dbo.MetaApiAccount / dbo.DeltaExchangeAccount               |
|        +------> dbo.Trade (TradingAccountId)                                |
+-----------------------------------------------------------------------------+

+-----------------------------------------------------------------------------+
| TIER 3: STRATEGY-TO-ACCOUNT BINDING (Execution Engine - Phase 1B.2 Step 3) |
|                                                                             |
|   Binding is NOT a column in dbo.Strategy.                                  |
|   A user may author 1 strategy and execute it across N accounts, or select  |
|   which trading account to execute against at runtime.                      |
|   Account-level strategy isolation is NOT implemented in schema today and   |
|   MUST NOT be claimed as an entity-level constraint.                        |
+-----------------------------------------------------------------------------+
```

### 1. User-Level Strategy Ownership
- Authoritative Owner: `Strategy.CreatedBy` stores the `StaffLoginId` of the creator.
- Multi-Tenancy Boundary: User A (`CreatedBy == 10`) cannot view, edit, transition, or activate User B's strategy (`CreatedBy == 20`).
- System Global Templates: `CreatedBy IS NULL`. These are system-wide blueprints. Standard users cannot mutate them and must clone them to create user-owned copies.

### 2. Trading-Account Ownership
- Authoritative Owner: `TradingAccount.CreatedBy` stores the `StaffLoginId`.
- A user can connect multiple broker accounts (e.g. MetaApi MT5 demo, Delta Exchange live).

### 3. Strategy-to-Account Binding
- There is **no database column** `Strategy.TradingAccountId`.
- Strategies are authored, validated, and approved independently of broker accounts.
- **Correction:** We explicitly retract any prior claim that "account-level isolation on strategies" is implemented or tested at the schema level. Strategy isolation is strictly **User-Level (`StaffLoginId`)**.

---

## 3. Server-Side Role and Account Status Verification

In `StrategyVersionLifecycleService.cs`, server-side role resolution now enforces:

```sql
SELECT slr.RoleId 
FROM dbo.StaffLoginRole slr
INNER JOIN dbo.StaffLogin sl ON slr.StaffLoginId = sl.StaffLoginId
INNER JOIN dbo.Role r ON slr.RoleId = r.RoleId
WHERE slr.StaffLoginId = @p0 
  AND slr.RoleId = 1 
  AND sl.Status = 1 
  AND r.Status = 1
```

### Verified Semantics:
1. `RoleId 1` is authoritatively `SuperAdmin` (`RoleTitle == 'SuperAdmin'`).
2. `Role.Status == 1` confirms the role itself is active.
3. `StaffLogin.Status == 1` confirms the user account is active.
4. If a user is disabled (`Status == 0`) or the role is inactive (`Status == 0`), SuperAdmin privilege is strictly denied.
5. Non-admin users are also checked for `StaffLogin.Status == 1`. Disabled user accounts cannot transition or mutate strategies.
