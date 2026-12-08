# MyTradeLab — Phase 1B.2 Step 2: Final Authorization Remediation Report
## Resolution of JWT Role Hydration & Legacy Controller SuperAdmin Inconsistency

- **Document Version:** 1.0
- **Date:** 2026-11-18 23:55 IST
- **Target Subsystem:** Security & Authentication (`JwtAuthenticationFilter.cs`, `SystemController.cs`)
- **Status:** **REMEDIATED, TESTED, AND VERIFIED (100% PASS)**

---

## 1. Vulnerability Analysis & Finding

### The Inconsistency
During the audit of `JwtAuthenticationFilter.cs` and `SystemController.cs`, a security gap was identified:

1. **Unfiltered JWT Role Hydration:**
   - In `JwtAuthenticationFilter.cs`:
     ```csharp
     // Vulnerable code:
     var activeRoles = authDb.StaffLoginRoles
         .Where(r => r.StaffLoginId == staffLogin.StaffLoginId)
         .Select(r => r.RoleId)
         .ToList();
     ```
   - The query did not join with `dbo.Role` to check `Role.Status == 1` (`(byte)Status.Active`).
   - If an administrator deactivated or suspended a role in `dbo.Role` (e.g. setting `Status = 2` or `0`), the deactivated role ID was still hydrated into the user's claims (`Claim(ClaimTypes.Role, "1")`).

2. **Downstream Trust in Role Claim:**
   - In `SystemController.SaveModel` and `DeleteModel`, authorization was checked using `ApiUserHelper.IsSuperAdmin(User)`.
   - `ApiUserHelper.IsSuperAdmin` checks:
     ```csharp
     return claimsPrincipal.HasClaim(ClaimTypes.Role, "1");
     ```
   - Because the disabled role was hydrated into claims, `ApiUserHelper.IsSuperAdmin` returned `true`.
   - Consequently, a user with a disabled SuperAdmin role retained the ability to mutate and delete `CreatedBy == null` global templates through legacy `SystemController` paths, whereas `StrategyVersionLifecycleService` strictly rejected them.

---

## 2. Source-Code Remediation

### 2.1 Corrected Role Hydration in `JwtAuthenticationFilter.cs`
In `JwtAuthenticationFilter.cs` (lines 69–75), the role hydration query was updated to perform an inner join between `StaffLoginRole` and `Role`, strictly filtering by `r.Status == (byte)Status.Active`:

```csharp
// Hydrate active roles directly from database to reflect real-time permission changes,
// joining with Role to ensure only roles with active status (Status == 1) are included
var activeRoles = (from slr in authDb.StaffLoginRoles
                   join r in authDb.Roles on slr.RoleId equals r.RoleId
                   where slr.StaffLoginId == staffLogin.StaffLoginId && r.Status == (byte)Status.Active
                   select slr.RoleId)
                  .ToList();
```

### 2.2 Security Invariants Enforced
1. **Disabled Role Invalidation:** If `Role.Status != 1`, the role is excluded from `activeRoles` and is **never** added to the `ClaimsIdentity`.
2. **Staff Account Validation Preserved:** `if (staffLogin.Status != (byte)Status.Active)` immediately aborts authentication with HTTP 401 Unauthorized (`"User account is inactive."`).
3. **Valid Active Roles Preserved:** All active roles continue to hydrate into claims normally, preserving all standard application functionality.
4. **Zero Client Trust:** Neither `StaffLoginId` nor `IsSuperAdmin` can be elevated or supplied by the caller; both are derived authoritatively from database state at request time.

---

## 3. Dedicated Regression Tests (`SystemControllerAuthorizationTests.cs`)

A new dedicated test suite with 12 tests was implemented in `D:\code\MyTradeLab\tests\MyTradeLab.Api.Tests\SystemControllerAuthorizationTests.cs`:

| # | Test Method | Scenario Tested | Outcome |
|---|---|---|---|
| 1 | `JwtAuthentication_ActiveSuperAdmin_HydratesSuperAdminRole` | Token for active user with active Role 1 hydrates `Role "1"` and `ApiUserHelper.IsSuperAdmin == true`. | `PASS` |
| 2 | `JwtAuthentication_DisabledSuperAdminRole_DoesNotHydrateSuperAdminRole` | Temporary user with inactive role (`Role.Status == 2`) does NOT hydrate Role claim. `ApiUserHelper.IsSuperAdmin == false`. | `PASS` |
| 3 | `JwtAuthentication_DisabledStaffAccount_AuthenticationRejected` | Token for disabled staff account (`StaffLogin.Status == 0`) returns HTTP 401 Unauthorized. | `PASS` |
| 4 | `SaveModel_ActiveSuperAdmin_AllowedOnGlobalTemplate` | Active SuperAdmin mutating `CreatedBy == null` global template succeeds with HTTP 200 OK. | `PASS` |
| 5 | `SaveModel_DisabledSuperAdminRole_DeniedOnGlobalTemplate` | User without active Role 1 claim attempting to mutate global template is rejected with HTTP 403 Forbidden. | `PASS` |
| 6 | `SaveModel_OrdinaryActiveUser_DeniedOnGlobalTemplate` | Ordinary active trader (RoleId 2) attempting to mutate global template is rejected with HTTP 403 Forbidden. | `PASS` |
| 7 | `SaveModel_AnonymousOrDisabledCaller_DeniedWithUnauthorized` | Unauthenticated caller rejected with HTTP 401 Unauthorized. | `PASS` |
| 8 | `SaveModel_OrdinaryUser_AllowedOnOwnModel_DeniedOnOtherUserModel` | User A can edit own strategy (HTTP 200); User A attempting to edit User B's strategy is rejected with HTTP 403 Forbidden. | `PASS` |
| 9 | `DeleteModel_ActiveSuperAdmin_AllowedOnGlobalTemplate` | Active SuperAdmin deleting global template succeeds with HTTP 200 OK. | `PASS` |
| 10 | `DeleteModel_DisabledSuperAdminRole_DeniedOnGlobalTemplate` | User without active Role 1 claim attempting to delete global template is rejected with HTTP 403 Forbidden. Model preserved in DB. | `PASS` |
| 11 | `DeleteModel_OrdinaryActiveUser_DeniedOnGlobalTemplate` | Ordinary active user attempting to delete global template is rejected with HTTP 403 Forbidden. | `PASS` |
| 12 | `DeleteModel_OrdinaryUser_AllowedOnOwnModel_DeniedOnOtherUserModel` | User A can delete own strategy (HTTP 200); User A attempting to delete User B's strategy is rejected with HTTP 403 Forbidden. | `PASS` |

---

## 4. Test & Build Execution Summary

- **`SystemControllerAuthorizationTests`:** **12/12 Passed** (100%).
- **`StrategyGuardianLifecycleTests`:** **48/48 Passed** (100%).
- **Full Backend Regression Suite:** **280/280 Passed** (100%, 0 failures, 0 skipped).
- **MSBuild Compilation:** `0 Error(s)`, `17 Warning(s)` (Baseline).
- **Production Database `MyTradeLab`:** Read-only verified; exactly 3 strategies, 3 versions, 3 audits, 2 staff logins, 2 roles. Zero writes.
