using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;
using System.Web.Http.Routing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Project;
using Project.Security;
using ProjectAPI.Controllers.api;
using ProjectAPI.Security;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    [Collection("StrategyGuardianDatabase")]
    public class SystemControllerAuthorizationTests
    {
        private const string TestConnectionString =
            "data source=.\\SQLEXPRESS01;initial catalog=MyTradeLab_Test;integrated security=True;trustservercertificate=True;MultipleActiveResultSets=True;";

        private SystemController CreateController(IPrincipal user)
        {
            var config = new HttpConfiguration();
            var request = new HttpRequestMessage();
            request.SetConfiguration(config);

            var controller = new SystemController
            {
                Request = request,
                Configuration = config,
                User = user
            };
            return controller;
        }

        private Strategy CreateTestStrategy(string name, int? createdBy = null)
        {
            using (var db = new MyTradeLabContext(TestConnectionString))
            {
                var strat = new Strategy
                {
                    Name = $"TEST_STRAT_{Guid.NewGuid().ToString("N").Substring(0, 8)}",
                    Description = "Strategy for authorization test",
                    Timeframe = "M15",
                    Status = 1,
                    CreatedBy = createdBy,
                    CreatedDate = DateTime.UtcNow
                };
                db.Strategies.Add(strat);
                db.SaveChanges();
                return strat;
            }
        }

        private void CleanupStrategy(int strategyId)
        {
            using (var db = new MyTradeLabContext(TestConnectionString))
            {
                var strat = db.Strategies.Find(strategyId);
                if (strat != null)
                {
                    db.Strategies.Remove(strat);
                    db.SaveChanges();
                }
            }
        }

        private ClaimsPrincipal CreatePrincipal(int staffLoginId, params int[] roleIds)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, staffLoginId.ToString()),
                new Claim(ClaimTypes.Name, $"user_{staffLoginId}")
            };
            foreach (var r in roleIds)
            {
                claims.Add(new Claim(ClaimTypes.Role, r.ToString()));
            }
            var identity = new ClaimsIdentity(claims, "TestAuth");
            return new ClaimsPrincipal(identity);
        }

        #region Task 2 & 3: JWT Role Hydration Verification

        [Fact]
        public async Task JwtAuthentication_ActiveSuperAdmin_HydratesSuperAdminRole()
        {
            // StaffLoginId 1 (admin) has RoleId 1 (SuperAdmin, Status 1) in MyTradeLab_Test
            var claims = new AuthClaims
            {
                StaffLoginId = 1,
                StaffId = 1,
                UserName = "admin",
                RoleIds = new List<int> { 1 },
                IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
            };
            string signingKey = AuthTokenService.GetSigningKey();
            string token = AuthTokenService.GenerateToken(claims, signingKey);

            var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost/api/System/SaveModel");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            var actionContext = new HttpActionContext
            {
                ControllerContext = new HttpControllerContext
                {
                    Request = request,
                    Configuration = new HttpConfiguration()
                }
            };
            var authContext = new HttpAuthenticationContext(actionContext, null);

            var filter = new JwtAuthenticationAttribute();
            await filter.AuthenticateAsync(authContext, CancellationToken.None);

            Assert.Null(authContext.ErrorResult);
            Assert.NotNull(authContext.Principal);
            Assert.True(authContext.Principal.Identity.IsAuthenticated);
            Assert.True(authContext.Principal.IsInRole("1"));
            Assert.True(ApiUserHelper.IsSuperAdmin(authContext.Principal));
            Assert.Equal(1, ApiUserHelper.GetCurrentStaffLoginId(authContext.Principal));
        }

        [Fact]
        public async Task JwtAuthentication_DisabledSuperAdminRole_DoesNotHydrateSuperAdminRole()
        {
            // Create a temporary user with an inactive role (Status == 2 / Inactive)
            int testStaffLoginId = 0;
            int testRoleId = 0;
            using (var db = new MyTradeLabContext(TestConnectionString))
            {
                // Create temporary inactive role
                db.Database.ExecuteSqlCommand(
                    "INSERT INTO dbo.Role (RoleTitle, Status, UpdatedDate) VALUES ('InactiveAdminRole', 2, GETUTCDATE())"
                );
                testRoleId = db.Database.SqlQuery<int>("SELECT CAST(IDENT_CURRENT('dbo.Role') AS INT)").First();

                // Create temporary active user
                string testUserName = $"test_user_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
                db.Database.ExecuteSqlCommand(
                    "INSERT INTO dbo.StaffLogin (StaffId, UserName, LoginPassword, Status, CreatedDate) VALUES (1, @p0, 'pwd', 1, GETUTCDATE())",
                    testUserName
                );
                testStaffLoginId = db.Database.SqlQuery<int>("SELECT CAST(IDENT_CURRENT('dbo.StaffLogin') AS INT)").First();

                // Assign inactive role to user
                db.Database.ExecuteSqlCommand(
                    "INSERT INTO dbo.StaffLoginRole (StaffLoginId, RoleId, UpdatedDate) VALUES (@p0, @p1, GETUTCDATE())",
                    testStaffLoginId, testRoleId
                );
            }

            try
            {
                var claims = new AuthClaims
                {
                    StaffLoginId = testStaffLoginId,
                    StaffId = 1,
                    UserName = "test_user",
                    RoleIds = new List<int> { testRoleId },
                    IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
                };
                string signingKey = AuthTokenService.GetSigningKey();
                string token = AuthTokenService.GenerateToken(claims, signingKey);

                var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost/api/System/SaveModel");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

                var actionContext = new HttpActionContext
                {
                    ControllerContext = new HttpControllerContext
                    {
                        Request = request,
                        Configuration = new HttpConfiguration()
                    }
                };
                var authContext = new HttpAuthenticationContext(actionContext, null);

                var filter = new JwtAuthenticationAttribute();
                await filter.AuthenticateAsync(authContext, CancellationToken.None);

                Assert.Null(authContext.ErrorResult);
                Assert.NotNull(authContext.Principal);
                // INVARIANT: Inactive role MUST NOT be hydrated into claims
                Assert.False(authContext.Principal.IsInRole(testRoleId.ToString()));
                Assert.False(authContext.Principal.IsInRole("1"));
                Assert.False(ApiUserHelper.IsSuperAdmin(authContext.Principal));
            }
            finally
            {
                using (var db = new MyTradeLabContext(TestConnectionString))
                {
                    db.Database.ExecuteSqlCommand("DELETE FROM dbo.StaffLoginRole WHERE StaffLoginId = @p0", testStaffLoginId);
                    db.Database.ExecuteSqlCommand("DELETE FROM dbo.StaffLogin WHERE StaffLoginId = @p0", testStaffLoginId);
                    db.Database.ExecuteSqlCommand("DELETE FROM dbo.Role WHERE RoleId = @p0", testRoleId);
                }
            }
        }

        [Fact]
        public async Task JwtAuthentication_DisabledStaffAccount_AuthenticationRejected()
        {
            // Create a disabled staff account (Status = 0)
            int testStaffLoginId = 0;
            using (var db = new MyTradeLabContext(TestConnectionString))
            {
                string testUserName = $"disabled_{Guid.NewGuid().ToString("N").Substring(0, 6)}";
                db.Database.ExecuteSqlCommand(
                    "INSERT INTO dbo.StaffLogin (StaffId, UserName, LoginPassword, Status, CreatedDate) VALUES (1, @p0, 'pwd', 0, GETUTCDATE())",
                    testUserName
                );
                testStaffLoginId = db.Database.SqlQuery<int>("SELECT CAST(IDENT_CURRENT('dbo.StaffLogin') AS INT)").First();
            }

            try
            {
                var claims = new AuthClaims
                {
                    StaffLoginId = testStaffLoginId,
                    StaffId = 1,
                    UserName = "disabled_user",
                    IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
                };
                string signingKey = AuthTokenService.GetSigningKey();
                string token = AuthTokenService.GenerateToken(claims, signingKey);

                var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost/api/System/SaveModel");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

                var actionContext = new HttpActionContext
                {
                    ControllerContext = new HttpControllerContext
                    {
                        Request = request,
                        Configuration = new HttpConfiguration()
                    }
                };
                var authContext = new HttpAuthenticationContext(actionContext, null);

                var filter = new JwtAuthenticationAttribute();
                await filter.AuthenticateAsync(authContext, CancellationToken.None);

                // INVARIANT: Disabled staff account must be immediately rejected with 401
                Assert.NotNull(authContext.ErrorResult);
            }
            finally
            {
                using (var db = new MyTradeLabContext(TestConnectionString))
                {
                    db.Database.ExecuteSqlCommand("DELETE FROM dbo.StaffLogin WHERE StaffLoginId = @p0", testStaffLoginId);
                }
            }
        }

        #endregion

        #region Task 3 & 4: SaveModel Authorization Tests

        [Fact]
        public void SaveModel_ActiveSuperAdmin_AllowedOnGlobalTemplate()
        {
            var globalStrat = CreateTestStrategy("Global Template Test", createdBy: null);
            try
            {
                // Active SuperAdmin principal (RoleId 1)
                var adminPrincipal = CreatePrincipal(1, 1);
                var controller = CreateController(adminPrincipal);

                var dto = new SystemController.ModelDto
                {
                    StrategyId = globalStrat.StrategyId,
                    Name = globalStrat.Name + " (Updated By Admin)",
                    Description = "Admin updated description",
                    Timeframe = "H1"
                };
                var requestModel = new RequestModel { request = JsonConvert.SerializeObject(dto) };

                var response = controller.SaveModel(requestModel);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                // Verify DB update
                using (var db = new MyTradeLabContext(TestConnectionString))
                {
                    var updated = db.Strategies.Find(globalStrat.StrategyId);
                    Assert.Equal(globalStrat.Name + " (Updated By Admin)", updated.Name);
                    Assert.Null(updated.CreatedBy); // Retains global template status
                }
            }
            finally
            {
                CleanupStrategy(globalStrat.StrategyId);
            }
        }

        [Fact]
        public async Task SaveModel_DisabledSuperAdminRole_DeniedOnGlobalTemplate()
        {
            var globalStrat = CreateTestStrategy("Global Template Protected", createdBy: null);
            try
            {
                // Principal for user whose SuperAdmin role is disabled (no Role 1 claim)
                var disabledAdminPrincipal = CreatePrincipal(42, 2); // Role 2 only, no Role 1
                var controller = CreateController(disabledAdminPrincipal);

                var dto = new SystemController.ModelDto
                {
                    StrategyId = globalStrat.StrategyId,
                    Name = "Tampered Name Attempt",
                    Description = "Unauthorized tamper attempt"
                };
                var requestModel = new RequestModel { request = JsonConvert.SerializeObject(dto) };

                var response = controller.SaveModel(requestModel);

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

                string content = await response.Content.ReadAsStringAsync();
                Assert.Contains("Global template strategies can only be managed by administrators", content);
            }
            finally
            {
                CleanupStrategy(globalStrat.StrategyId);
            }
        }

        [Fact]
        public async Task SaveModel_OrdinaryActiveUser_DeniedOnGlobalTemplate()
        {
            var globalStrat = CreateTestStrategy("Global Template Ordinary User Protected", createdBy: null);
            try
            {
                // Ordinary active trader (StaffLoginId 2, Role 2)
                var ordinaryPrincipal = CreatePrincipal(2, 2);
                var controller = CreateController(ordinaryPrincipal);

                var dto = new SystemController.ModelDto
                {
                    StrategyId = globalStrat.StrategyId,
                    Name = "Ordinary User Overwrite Attempt"
                };
                var requestModel = new RequestModel { request = JsonConvert.SerializeObject(dto) };

                var response = controller.SaveModel(requestModel);

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

                string content = await response.Content.ReadAsStringAsync();
                Assert.Contains("Global template strategies can only be managed by administrators", content);
            }
            finally
            {
                CleanupStrategy(globalStrat.StrategyId);
            }
        }

        [Fact]
        public void SaveModel_AnonymousOrDisabledCaller_DeniedWithUnauthorized()
        {
            var controller = CreateController(new ClaimsPrincipal()); // Empty unauthenticated principal

            var dto = new SystemController.ModelDto
            {
                StrategyId = 1,
                Name = "Unauthenticated Attempt"
            };
            var requestModel = new RequestModel { request = JsonConvert.SerializeObject(dto) };

            var response = controller.SaveModel(requestModel);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task SaveModel_OrdinaryUser_AllowedOnOwnModel_DeniedOnOtherUserModel()
        {
            var user1Strat = CreateTestStrategy("User 1 Strategy", createdBy: 100);
            var user2Strat = CreateTestStrategy("User 2 Strategy", createdBy: 200);
            try
            {
                var user1Principal = CreatePrincipal(100, 2);
                var controller = CreateController(user1Principal);

                // 1. User 1 edits their own model -> SUCCEEDS (200 OK)
                var ownDto = new SystemController.ModelDto
                {
                    StrategyId = user1Strat.StrategyId,
                    Name = "User 1 Updated Own Strategy"
                };
                var ownResponse = controller.SaveModel(new RequestModel { request = JsonConvert.SerializeObject(ownDto) });
                Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);

                // 2. User 1 attempts to edit User 2's model -> DENIED (403 Forbidden)
                var otherDto = new SystemController.ModelDto
                {
                    StrategyId = user2Strat.StrategyId,
                    Name = "Cross User Tamper Attempt"
                };
                var otherResponse = controller.SaveModel(new RequestModel { request = JsonConvert.SerializeObject(otherDto) });
                Assert.Equal(HttpStatusCode.Forbidden, otherResponse.StatusCode);

                string content = await otherResponse.Content.ReadAsStringAsync();
                Assert.Contains("You do not own this model", content);
            }
            finally
            {
                CleanupStrategy(user1Strat.StrategyId);
                CleanupStrategy(user2Strat.StrategyId);
            }
        }

        #endregion

        #region Task 3 & 4: DeleteModel Authorization Tests

        [Fact]
        public void DeleteModel_ActiveSuperAdmin_AllowedOnGlobalTemplate()
        {
            var globalStrat = CreateTestStrategy("Global Template For Deletion", createdBy: null);
            try
            {
                var adminPrincipal = CreatePrincipal(1, 1);
                var controller = CreateController(adminPrincipal);

                var dto = new SystemController.ModelDto { StrategyId = globalStrat.StrategyId };
                var requestModel = new RequestModel { request = JsonConvert.SerializeObject(dto) };

                var response = controller.DeleteModel(requestModel);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                using (var db = new MyTradeLabContext(TestConnectionString))
                {
                    var deleted = db.Strategies.Find(globalStrat.StrategyId);
                    Assert.Null(deleted);
                }
            }
            finally
            {
                CleanupStrategy(globalStrat.StrategyId);
            }
        }

        [Fact]
        public async Task DeleteModel_DisabledSuperAdminRole_DeniedOnGlobalTemplate()
        {
            var globalStrat = CreateTestStrategy("Global Template Delete Protection", createdBy: null);
            try
            {
                // User whose SuperAdmin role is disabled (no Role 1 claim)
                var disabledAdminPrincipal = CreatePrincipal(50, 2);
                var controller = CreateController(disabledAdminPrincipal);

                var dto = new SystemController.ModelDto { StrategyId = globalStrat.StrategyId };
                var requestModel = new RequestModel { request = JsonConvert.SerializeObject(dto) };

                var response = controller.DeleteModel(requestModel);

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

                string content = await response.Content.ReadAsStringAsync();
                Assert.Contains("Global template strategies can only be managed by administrators", content);

                // Verify strategy still exists in database
                using (var db = new MyTradeLabContext(TestConnectionString))
                {
                    var preserved = db.Strategies.Find(globalStrat.StrategyId);
                    Assert.NotNull(preserved);
                }
            }
            finally
            {
                CleanupStrategy(globalStrat.StrategyId);
            }
        }

        [Fact]
        public async Task DeleteModel_OrdinaryActiveUser_DeniedOnGlobalTemplate()
        {
            var globalStrat = CreateTestStrategy("Global Template Ordinary Delete Protected", createdBy: null);
            try
            {
                var ordinaryPrincipal = CreatePrincipal(2, 2);
                var controller = CreateController(ordinaryPrincipal);

                var dto = new SystemController.ModelDto { StrategyId = globalStrat.StrategyId };
                var requestModel = new RequestModel { request = JsonConvert.SerializeObject(dto) };

                var response = controller.DeleteModel(requestModel);

                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

                string content = await response.Content.ReadAsStringAsync();
                Assert.Contains("Global template strategies can only be managed by administrators", content);
            }
            finally
            {
                CleanupStrategy(globalStrat.StrategyId);
            }
        }

        [Fact]
        public async Task DeleteModel_OrdinaryUser_AllowedOnOwnModel_DeniedOnOtherUserModel()
        {
            var user1Strat = CreateTestStrategy("User 1 Deletable Strategy", createdBy: 100);
            var user2Strat = CreateTestStrategy("User 2 Protected Strategy", createdBy: 200);
            try
            {
                var user1Principal = CreatePrincipal(100, 2);
                var controller = CreateController(user1Principal);

                // 1. User 1 deletes their own model -> SUCCEEDS (200 OK)
                var ownDto = new SystemController.ModelDto { StrategyId = user1Strat.StrategyId };
                var ownResponse = controller.DeleteModel(new RequestModel { request = JsonConvert.SerializeObject(ownDto) });
                Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);

                // 2. User 1 attempts to delete User 2's model -> DENIED (403 Forbidden)
                var otherDto = new SystemController.ModelDto { StrategyId = user2Strat.StrategyId };
                var otherResponse = controller.DeleteModel(new RequestModel { request = JsonConvert.SerializeObject(otherDto) });
                Assert.Equal(HttpStatusCode.Forbidden, otherResponse.StatusCode);

                string content = await otherResponse.Content.ReadAsStringAsync();
                Assert.Contains("You do not own this model", content);
            }
            finally
            {
                CleanupStrategy(user1Strat.StrategyId);
                CleanupStrategy(user2Strat.StrategyId);
            }
        }

        #endregion
    }
}
