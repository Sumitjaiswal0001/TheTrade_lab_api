# MyTradeLab — Phase 1B.2 Step 2 Remediation
## Ownership and Authorization Audit Report

- **Document Version:** 1.0 (Remediated)
- **Target Components:** `StrategyVersionLifecycleService.cs`, `SystemController.cs`, `JwtAuthenticationFilter.cs`
- **Audit Target:** Strategy Ownership, Multi-Tenancy Isolation, and Privilege Elevation Prevention

---

## 1. Authoritative Identity & Ownership Model

In MyTradeLab, user identity and ownership flow through three primary entities:

```
+-------------------------------------------------------------+
|                      dbo.StaffLogin                         |
|  - StaffLoginId (PK, int identity)                          |
|  - UserName (nvarchar)                                      |
+-------------------------------------------------------------+
                               |
                               | 1:N
                               v
+-------------------------------------------------------------+
|                    dbo.StaffLoginRole                       |
|  - StaffLoginRoleId (PK)                                    |
|  - StaffLoginId (FK -> StaffLogin)                          |
|  - RoleId (FK -> Role: 1 = SuperAdmin, 2 = Trader/Staff)    |
+-------------------------------------------------------------+
                               |
                               | 1:N (CreatedBy)
                               v
+-------------------------------------------------------------+
|                       dbo.Strategy                          |
|  - StrategyId (PK, int identity)                            |
|  - Name (nvarchar)                                          |
|  - CreatedBy (int?, FK -> StaffLogin.StaffLoginId)          |
|  - ActiveVersionId (int?, FK -> StrategyVersion)            |
+-------------------------------------------------------------+
                               |
                               | 1:N
                               v
+-------------------------------------------------------------+
|                    dbo.StrategyVersion                      |
|  - StrategyVersionId (PK, int identity)                     |
|  - StrategyId (FK -> Strategy.StrategyId)                   |
|  - LifecycleState (DRAFT, APPROVED, ACTIVE, etc.)           |
|  - CreatedBy (int?, FK -> StaffLogin.StaffLoginId)          |
+-------------------------------------------------------------+
```

### Analysis of Entities & Discrepancies
- **`StaffLoginId` vs `CreatedBy`:** The `Strategy.CreatedBy` and `StrategyVersion.CreatedBy` fields store the `StaffLoginId` of the user who authored the strategy.
- **`TradingAccountId`:** Belongs to live broker accounts (MetaApi, Delta Exchange). Trading accounts are mapped to `StaffLoginId` via `TradingAccount.StaffLoginId`. Strategies are owned at the user/tenant level (`StaffLoginId`), not locked to a single broker connection, allowing a strategy to be shared across multiple broker accounts owned by the same user.
- **Global Templates (`CreatedBy IS NULL`):** Seeded strategies (e.g. `Fair Value Gap & Liquidity Sweep`, `London Open Breakout`) have `CreatedBy = NULL`. They serve as read-only blueprints.

---

## 2. Identified Vulnerabilities & Applied Remediations

### Vulnerability 1: Client-Controlled Privilege Elevation (`isSuperAdmin`)
- **Initial Flaw:** Several service methods accepted `bool isSuperAdmin = false` as an optional parameter. If an untrusted caller or API layer passed `isSuperAdmin: true`, lifecycle restrictions were bypassed.
- **Remediation:** Removed reliance on caller-supplied boolean. Implemented authoritative server-side role resolution:
  ```csharp
  private static bool ResolveServerSideSuperAdmin(MyTradeLabContext db, int actorStaffLoginId)
  {
      if (actorStaffLoginId <= 0) return false;
      try
      {
          return db.Database.SqlQuery<int>(
              "SELECT RoleId FROM dbo.StaffLoginRole WHERE StaffLoginId = @p0 AND RoleId = 1",
              actorStaffLoginId
          ).Any();
      }
      catch
      {
          return false;
      }
  }
  ```
  The parameter `isSuperAdmin` in the public interface is ignored; the server always queries `dbo.StaffLoginRole` directly for the authenticated `actorStaffLoginId`.

---

### Vulnerability 2: Ambiguous `CreatedBy IS NULL` Authorization
- **Initial Flaw:** A check of the form `if (strat.CreatedBy != null && strat.CreatedBy != callerId)` allowed any authenticated user to edit or delete `CreatedBy IS NULL` strategies because `strat.CreatedBy != null` evaluated to `false`.
- **Remediation:** Formalized the **System Global Template Policy**:
  ```csharp
  private static bool ValidateStrategyAccess(MyTradeLabContext db, Strategy strategy, int actorStaffLoginId, out string failureReason)
  {
      failureReason = null;
      bool isSuperAdmin = ResolveServerSideSuperAdmin(db, actorStaffLoginId);
      if (isSuperAdmin)
      {
          return true;
      }

      // Global Template Strategy (CreatedBy IS NULL):
      // Normal users cannot mutate or transition global templates directly.
      if (!strategy.CreatedBy.HasValue)
      {
          failureReason = "Access Denied: Global template strategies can only be managed by administrators. Please clone this strategy to manage your own version.";
          return false;
      }

      // User-owned Strategy:
      if (strategy.CreatedBy.Value != actorStaffLoginId)
      {
          failureReason = "Access Denied: You do not own this strategy.";
          return false;
      }

      return true;
  }
  ```

---

### Vulnerability 3: Cross-User Tenant Leaks
- **Protection:**
  - Standard users (`RoleId != 1`) can only transition, activate, pause, or edit rules for strategies where `strategy.CreatedBy == actorStaffLoginId`.
  - Attempts by User B to access User A's strategy are strictly rejected with `FORBIDDEN` (`403`).
  - Cross-user tests verified in `Lifecycle_CrossUserAccess_TransitionAndRuleUpdate_Rejected`.

---

## 3. Authorization Matrix Across All Operations

| Actor Type | Operation | User-Owned Strategy (Self) | User-Owned Strategy (Other) | Global Template (`CreatedBy IS NULL`) |
|---|---|---|---|---|
| **SuperAdmin (Role 1)** | `TransitionState` | Allowed | Allowed | Allowed |
| **SuperAdmin (Role 1)** | `UpdateRules` | Allowed (DRAFT only) | Allowed (DRAFT only) | Allowed (DRAFT only) |
| **SuperAdmin (Role 1)** | `ActivateVersion` | Allowed | Allowed | Allowed |
| **SuperAdmin (Role 1)** | `PauseActiveVersion` | Allowed | Allowed | Allowed |
| **Standard User (Role 2)** | `TransitionState` | Allowed | **DENIED (FORBIDDEN)** | **DENIED (FORBIDDEN)** |
| **Standard User (Role 2)** | `UpdateRules` | Allowed (DRAFT only) | **DENIED (FORBIDDEN)** | **DENIED (FORBIDDEN)** |
| **Standard User (Role 2)** | `ActivateVersion` | Allowed | **DENIED (FORBIDDEN)** | **DENIED (FORBIDDEN)** |
| **Standard User (Role 2)** | `PauseActiveVersion` | Allowed | **DENIED (FORBIDDEN)** | **DENIED (FORBIDDEN)** |
| **Anonymous / Actor <= 0** | Any Operation | **DENIED (UNAUTHORIZED)** | **DENIED (UNAUTHORIZED)** | **DENIED (UNAUTHORIZED)** |

---

## 4. Test Verification Evidence

All policies were verified against `MyTradeLab_Test`:
1. `Lifecycle_NullOwner_GlobalTemplate_AccessRejectedForNormalUser` — Passed
2. `Lifecycle_NullOwner_GlobalTemplate_AllowedForSuperAdmin` — Passed
3. `Lifecycle_ClientSupplied_IsSuperAdminTrue_CannotBypassServerAuthorization` — Passed
4. `Lifecycle_CrossUserAccess_TransitionAndRuleUpdate_Rejected` — Passed
