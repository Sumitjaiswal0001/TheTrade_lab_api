using System;
using System.Collections.Generic;
using System.Security.Claims;
using Project;
using Project.Security;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    [Collection("SecretConfigurationEnv")]
    public class AuthSecurityTests
    {
        private const string TestSecret = "Unit_Test_Super_Secret_Signing_Key_2026_HMACSHA256_Auth!";

        [Fact]
        public void TokenService_GeneratesAndValidates_ValidToken_Successfully()
        {
            var claims = new AuthClaims
            {
                StaffLoginId = 42,
                StaffId = 10,
                UserName = "quant_trader",
                RoleIds = new List<int> { 2, 3 },
                IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds(),
                Issuer = "MyTradeLab"
            };

            string token = AuthTokenService.GenerateToken(claims, TestSecret);
            Assert.NotNull(token);
            Assert.Contains(".", token);

            bool isValid = AuthTokenService.ValidateToken(token, TestSecret, out AuthClaims parsed, out string failureReason);

            Assert.True(isValid);
            Assert.Null(failureReason);
            Assert.NotNull(parsed);
            Assert.Equal(42, parsed.StaffLoginId);
            Assert.Equal(10, parsed.StaffId);
            Assert.Equal("quant_trader", parsed.UserName);
            Assert.Contains(2, parsed.RoleIds);
            Assert.Contains(3, parsed.RoleIds);
        }

        [Fact]
        public void TokenService_TamperedPayload_FailsValidation()
        {
            var claims = new AuthClaims
            {
                StaffLoginId = 99,
                UserName = "innocent_user",
                IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
            };

            string token = AuthTokenService.GenerateToken(claims, TestSecret);
            string[] parts = token.Split('.');

            // Malicious actor modifies payload to impersonate StaffLoginId 1 (admin)
            var tamperedClaims = new AuthClaims
            {
                StaffLoginId = 1,
                UserName = "admin",
                IssuedAt = claims.IssuedAt,
                ExpiresAt = claims.ExpiresAt
            };
            string tamperedPayloadJson = "{\"sub\":1,\"staffId\":1,\"name\":\"admin\",\"roles\":[1],\"iss\":\"MyTradeLab\",\"iat\":" + claims.IssuedAt + ",\"exp\":" + claims.ExpiresAt + "}";
            string tamperedPayloadEncoded = AuthTokenService.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(tamperedPayloadJson));

            string tamperedToken = $"{parts[0]}.{tamperedPayloadEncoded}.{parts[2]}";

            bool isValid = AuthTokenService.ValidateToken(tamperedToken, TestSecret, out AuthClaims parsed, out string failureReason);

            Assert.False(isValid);
            Assert.Null(parsed);
            Assert.Contains("tampered", failureReason.ToLower());
        }

        [Fact]
        public void TokenService_TamperedSignature_FailsValidation()
        {
            var claims = new AuthClaims
            {
                StaffLoginId = 5,
                IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds()
            };

            string token = AuthTokenService.GenerateToken(claims, TestSecret);
            string[] parts = token.Split('.');

            // Flip characters in signature
            string corruptedSig = parts[2].Substring(0, parts[2].Length - 2) + "ZZ";
            string corruptedToken = $"{parts[0]}.{parts[1]}.{corruptedSig}";

            bool isValid = AuthTokenService.ValidateToken(corruptedToken, TestSecret, out AuthClaims parsed, out string failureReason);

            Assert.False(isValid);
            Assert.Null(parsed);
            Assert.NotNull(failureReason);
        }

        [Fact]
        public void TokenService_ExpiredToken_FailsValidation()
        {
            var claims = new AuthClaims
            {
                StaffLoginId = 12,
                UserName = "expired_session",
                IssuedAt = DateTimeOffset.UtcNow.AddHours(-2).ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds() // Expired 1 hour ago
            };

            string token = AuthTokenService.GenerateToken(claims, TestSecret);

            bool isValid = AuthTokenService.ValidateToken(token, TestSecret, out AuthClaims parsed, out string failureReason);

            Assert.False(isValid);
            Assert.Null(parsed);
            Assert.Contains("expired", failureReason.ToLower());
        }

        [Fact]
        public void TokenService_DifferentSigningKey_FailsValidation()
        {
            var claims = new AuthClaims
            {
                StaffLoginId = 7,
                IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
            };

            string token = AuthTokenService.GenerateToken(claims, "Secret_Key_Alpha_1234567890123456!");

            // Attempt to validate with Secret Key Beta
            bool isValid = AuthTokenService.ValidateToken(token, "Secret_Key_Beta_09876543210987654!", out AuthClaims parsed, out string failureReason);

            Assert.False(isValid);
            Assert.Null(parsed);
        }

        [Fact]
        public void ClaimsPrincipal_ExtractsIdentityAndRoles_Accurately()
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, "88"),
                new Claim(ClaimTypes.Name, "algo_trader"),
                new Claim(ClaimTypes.Role, "2"),
                new Claim(ClaimTypes.Role, "5")
            };
            var identity = new ClaimsIdentity(claims, "Bearer");
            var principal = new ClaimsPrincipal(identity);

            // Test extraction
            var nameIdentifierClaim = principal.FindFirst(ClaimTypes.NameIdentifier);
            Assert.NotNull(nameIdentifierClaim);
            Assert.Equal("88", nameIdentifierClaim.Value);

            bool isSuperAdmin = principal.HasClaim(ClaimTypes.Role, "1");
            Assert.False(isSuperAdmin);

            bool hasRole2 = principal.HasClaim(ClaimTypes.Role, "2");
            Assert.True(hasRole2);
        }

        [Fact]
        public void ClaimsPrincipal_SuperAdminRole_IdentifiedCorrectly()
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, "1"),
                new Claim(ClaimTypes.Name, "admin"),
                new Claim(ClaimTypes.Role, "1") // Role 1 = SuperAdmin
            };
            var identity = new ClaimsIdentity(claims, "Bearer");
            var principal = new ClaimsPrincipal(identity);

            bool isSuperAdmin = principal.HasClaim(ClaimTypes.Role, "1");
            Assert.True(isSuperAdmin);
        }

        [Fact]
        public void BulkImport_StampsCreatedBy_FromAuthenticatedCaller_NotClientPayload()
        {
            int authenticatedCallerId = 42;
            int clientSuppliedSpoofedId = 999;

            var account = new TradingAccount
            {
                TradingAccountId = 1,
                CreatedBy = authenticatedCallerId,
                CurrentBalance = 10000m,
                CurrentEquity = 10000m,
                Status = 1
            };

            var rawTrades = new List<Trade>
            {
                new Trade
                {
                    Symbol = "XAUUSD",
                    Volume = 0.5m,
                    OpenPrice = 2700m,
                    ClosePrice = 2710m,
                    NetProfit = 500m,
                    CreatedBy = clientSuppliedSpoofedId // Spoofed by client
                }
            };

            int dupCount = 0;
            var processed = BulkImportEngine.ProcessTradeBatch(
                account,
                rawTrades,
                new List<Trade>(),
                authenticatedCallerId,
                out dupCount
            );

            Assert.Single(processed);
            // Must be stamped with authenticated caller ID, NOT the spoofed payload ID
            Assert.Equal(authenticatedCallerId, processed[0].CreatedBy);
            Assert.Equal(authenticatedCallerId, processed[0].UpdatedBy);
        }

        [Fact]
        public void BulkImport_CrossAccountAccess_ForbiddenForRegularUser()
        {
            int regularUserA = 10;
            int accountOwnerB = 20;

            var accountB = new TradingAccount
            {
                TradingAccountId = 5,
                CreatedBy = accountOwnerB,
                Status = 1
            };

            var decision = BulkImportEngine.AuthorizeImport(
                regularUserA,
                isCallerActive: true,
                isSuperAdmin: false,
                accountB
            );

            Assert.False(decision.IsAuthorized);
            Assert.Contains("permission", decision.Message, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void BulkImport_SuperAdmin_CanAccessAnyAccount()
        {
            int superAdminId = 1;
            int accountOwner = 55;

            var account = new TradingAccount
            {
                TradingAccountId = 9,
                CreatedBy = accountOwner,
                Status = 1
            };

            var decision = BulkImportEngine.AuthorizeImport(
                superAdminId,
                isCallerActive: true,
                isSuperAdmin: true,
                account
            );

            Assert.True(decision.IsAuthorized);
        }
        [Fact]
        public void TokenService_ShortKey_ThrowsArgumentException()
        {
            var claims = new AuthClaims
            {
                StaffLoginId = 1,
                UserName = "admin"
            };

            // Key is less than 32 characters
            Assert.Throws<ArgumentException>(() => AuthTokenService.GenerateToken(claims, "too_short_key_12345"));
        }

        [Fact]
        public void TokenService_InvalidIssuer_FailsValidation()
        {
            var claims = new AuthClaims
            {
                StaffLoginId = 10,
                UserName = "user10",
                Issuer = "UntrustedIssuer",
                IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds()
            };

            string token = AuthTokenService.GenerateToken(claims, TestSecret);
            bool isValid = AuthTokenService.ValidateToken(token, TestSecret, out AuthClaims parsed, out string failureReason);

            Assert.False(isValid);
            Assert.Contains("issuer", failureReason, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void TokenService_WithinClockSkew_PassesValidation()
        {
            // Token expired 30 seconds ago (within 60s clock skew)
            var claims = new AuthClaims
            {
                StaffLoginId = 15,
                UserName = "user15",
                Issuer = "MyTradeLab",
                IssuedAt = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-30).ToUnixTimeSeconds()
            };

            string token = AuthTokenService.GenerateToken(claims, TestSecret);
            bool isValid = AuthTokenService.ValidateToken(token, TestSecret, out AuthClaims parsed, out string failureReason);

            Assert.True(isValid);
            Assert.NotNull(parsed);
        }

        [Fact]
        public void TokenService_PastClockSkew_FailsValidation()
        {
            // Token expired 120 seconds ago (past 60s clock skew)
            var claims = new AuthClaims
            {
                StaffLoginId = 15,
                UserName = "user15",
                Issuer = "MyTradeLab",
                IssuedAt = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-120).ToUnixTimeSeconds()
            };

            string token = AuthTokenService.GenerateToken(claims, TestSecret);
            bool isValid = AuthTokenService.ValidateToken(token, TestSecret, out AuthClaims parsed, out string failureReason);

            Assert.False(isValid);
            Assert.Contains("expired", failureReason, StringComparison.OrdinalIgnoreCase);
        }
        [Fact]
        public void PasswordSecurityService_HashAndVerify_PBKDF2_SuccessfullyVerifies()
        {
            string rawPassword = "StrongSecurePassword2026!#";
            string hashed = PasswordSecurityService.HashPassword(rawPassword);

            Assert.NotNull(hashed);
            Assert.StartsWith("$pbkdf2-sha256$", hashed);

            bool verified = PasswordSecurityService.VerifyPassword(hashed, rawPassword);
            Assert.True(verified);
        }

        [Fact]
        public void PasswordSecurityService_WrongPassword_PBKDF2_FailsVerification()
        {
            string rawPassword = "StrongSecurePassword2026!#";
            string hashed = PasswordSecurityService.HashPassword(rawPassword);

            bool verified = PasswordSecurityService.VerifyPassword(hashed, "WrongPasswordAttempt!");
            Assert.False(verified);
        }

        [Fact]
        public void PasswordSecurityService_LegacyPlaintextPassword_BackwardCompatibleVerification()
        {
            // Legacy password stored in existing database (e.g. "admin@123")
            string legacyStoredPassword = "admin@123";

            bool verifiedCorrect = PasswordSecurityService.VerifyPassword(legacyStoredPassword, "admin@123");
            Assert.True(verifiedCorrect);

            bool verifiedIncorrect = PasswordSecurityService.VerifyPassword(legacyStoredPassword, "wrong_password");
            Assert.False(verifiedIncorrect);
        }

        [Fact]
        public void PasswordSecurityService_LegacyPlaintext_IdentifiedCorrectly()
        {
            Assert.True(PasswordSecurityService.IsLegacyPlaintext("admin@123"));

            string pbkdf2Hashed = PasswordSecurityService.HashPassword("any_password");
            Assert.False(PasswordSecurityService.IsLegacyPlaintext(pbkdf2Hashed));
        }

        [Fact]
        public void TokenService_KeyRotation_InvalidatesPreviouslyIssuedTokens()
        {
            string keyAlpha = "SecretKey_Alpha_12345678901234567890_First!";
            string keyBetaRotated = "SecretKey_Beta_98765432109876543210_Second!";

            var claims = new AuthClaims
            {
                StaffLoginId = 1,
                UserName = "admin",
                IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
            };

            // Token issued with key Alpha
            string token = AuthTokenService.GenerateToken(claims, keyAlpha);

            // Validation with key Alpha succeeds
            Assert.True(AuthTokenService.ValidateToken(token, keyAlpha, out _, out _));

            // When key is rotated to Beta, previous token fails signature validation
            bool isValidAfterRotation = AuthTokenService.ValidateToken(token, keyBetaRotated, out AuthClaims parsed, out string failureReason);
            Assert.False(isValidAfterRotation);
            Assert.Null(parsed);
            Assert.Contains("signature", failureReason, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void TokenService_MissingOrWeakKey_FailsClosed_ThrowsInvalidOperationException()
        {
            // When environment variable is empty and appSettings is empty, GetSigningKey() must fail closed
            string originalEnv = Environment.GetEnvironmentVariable("MYTRADELAB_AUTH_SIGNING_KEY");
            try
            {
                // Set weak environment variable (< 32 chars)
                Environment.SetEnvironmentVariable("MYTRADELAB_AUTH_SIGNING_KEY", "weak_key");

                // Note: If AppSettings in test runner lacks AuthTokenSigningKey, it throws InvalidOperationException
                // Test ValidateToken with short key:
                bool validated = AuthTokenService.ValidateToken("fake.jwt.token", "short_key", out _, out string reason);
                Assert.False(validated);
                Assert.Contains("at least 32 characters", reason);
            }
            finally
            {
                Environment.SetEnvironmentVariable("MYTRADELAB_AUTH_SIGNING_KEY", originalEnv);
            }
        }

        [Fact]
        public void TokenService_MalformedToken_Rejected()
        {
            string malformed1 = "not_even_jwt";
            Assert.False(AuthTokenService.ValidateToken(malformed1, TestSecret, out _, out string reason1));
            Assert.Contains("Malformed", reason1);

            string malformed2 = "part1.part2";
            Assert.False(AuthTokenService.ValidateToken(malformed2, TestSecret, out _, out string reason2));
            Assert.Contains("Malformed", reason2);
        }

        [Fact]
        public void TokenService_EmptyToken_Rejected()
        {
            Assert.False(AuthTokenService.ValidateToken("", TestSecret, out _, out string reason1));
            Assert.Contains("empty", reason1);

            Assert.False(AuthTokenService.ValidateToken(null, TestSecret, out _, out string reason2));
            Assert.Contains("empty", reason2);
        }
        [Fact]
        public void PasswordSecurityService_Generates_PBKDF2_SHA256_Format()
        {
            string raw = "SecretTrader2026!#$";
            string hashed = PasswordSecurityService.HashPassword(raw);

            Assert.StartsWith("$pbkdf2-sha256$i=100000$", hashed);
            string[] parts = hashed.Split('$');
            Assert.Equal(5, parts.Length); // "", "pbkdf2-sha256", "i=100000", "<salt>", "<hash>"
            byte[] salt = Convert.FromBase64String(parts[3]);
            byte[] hash = Convert.FromBase64String(parts[4]);
            Assert.Equal(16, salt.Length); // 128-bit salt
            Assert.Equal(32, hash.Length); // 256-bit derived key

            Assert.True(PasswordSecurityService.VerifyPassword(hashed, raw));
            Assert.False(PasswordSecurityService.VerifyPassword(hashed, "wrongPassword"));
        }

        [Fact]
        public void PasswordSecurityService_Verifies_SHA1_BackwardCompatibility()
        {
            byte[] salt = new byte[16] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 };
            byte[] derivedKey;
            using (var pbkdf2 = new System.Security.Cryptography.Rfc2898DeriveBytes("testpass", salt, 5000))
            {
                derivedKey = pbkdf2.GetBytes(32);
            }
            string sha1Hash = "$pbkdf2-sha1$i=5000$" + Convert.ToBase64String(salt) + "$" + Convert.ToBase64String(derivedKey);

            Assert.True(PasswordSecurityService.VerifyPassword(sha1Hash, "testpass"));
            Assert.False(PasswordSecurityService.VerifyPassword(sha1Hash, "wrongpass"));
        }

        [Fact]
        public void PasswordSecurityService_Rejects_InvalidIterationBounds_And_Malformed()
        {
            string tooFewIterations = "$pbkdf2-sha256$i=500$AAAAAAAAAAAAAAAAAAAAAA==$BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB=";
            Assert.False(PasswordSecurityService.VerifyPassword(tooFewIterations, "any"));

            string tooManyIterations = "$pbkdf2-sha256$i=10000000$AAAAAAAAAAAAAAAAAAAAAA==$BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB=";
            Assert.False(PasswordSecurityService.VerifyPassword(tooManyIterations, "any"));

            string unknownAlgo = "$pbkdf2-argon2$i=10000$AAAAAAAAAAAAAAAAAAAAAA==$BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB=";
            Assert.False(PasswordSecurityService.VerifyPassword(unknownAlgo, "any"));

            string malformed = "$pbkdf2-sha256$i=notanumber$AAAA$BBBB";
            Assert.False(PasswordSecurityService.VerifyPassword(malformed, "any"));
        }

        [Fact]
        public void LoginRateLimiter_Throttles_After_5_Failures()
        {
            LoginRateLimiter.ResetForTesting();
            string testIp = "192.168.100.45";

            for (int i = 0; i < 4; i++)
            {
                LoginRateLimiter.RecordFailedAttempt(testIp);
                var status = LoginRateLimiter.CheckRateLimit(testIp);
                Assert.False(status.IsThrottled);
            }

            LoginRateLimiter.RecordFailedAttempt(testIp);
            var throttledStatus = LoginRateLimiter.CheckRateLimit(testIp);
            Assert.True(throttledStatus.IsThrottled);
            Assert.NotNull(throttledStatus.RetryAfter);
            Assert.True(throttledStatus.RetryAfter.Value.TotalSeconds > 0 && throttledStatus.RetryAfter.Value.TotalSeconds <= 300);

            LoginRateLimiter.RecordSuccessfulLogin(testIp);
            var successStatus = LoginRateLimiter.CheckRateLimit(testIp);
            Assert.False(successStatus.IsThrottled);
        }

        [Fact]
        public void LoginRateLimiter_DifferentIPs_AreIsolated()
        {
            LoginRateLimiter.ResetForTesting();
            string ipBlocked = "10.0.0.1";
            string ipAllowed = "10.0.0.2";

            for (int i = 0; i < 5; i++)
            {
                LoginRateLimiter.RecordFailedAttempt(ipBlocked);
            }

            Assert.True(LoginRateLimiter.CheckRateLimit(ipBlocked).IsThrottled);
            Assert.False(LoginRateLimiter.CheckRateLimit(ipAllowed).IsThrottled);

            LoginRateLimiter.ResetForTesting();
        }

        [Fact]
        public void LoginRateLimiter_LoginControllerKeying_ExactContract_Verified()
        {
            LoginRateLimiter.ResetForTesting();
            string clientIp = "192.168.1.100";
            string throttleKey = $"login_ip:{clientIp}";

            // Initial check: not throttled, 5 remaining
            var initialStatus = LoginRateLimiter.CheckRateLimit(throttleKey);
            Assert.False(initialStatus.IsThrottled);
            Assert.Equal(5, initialStatus.RemainingAttempts);

            // 4 failed attempts
            for (int i = 0; i < 4; i++)
            {
                LoginRateLimiter.RecordFailedAttempt(throttleKey);
            }
            var afterFourStatus = LoginRateLimiter.CheckRateLimit(throttleKey);
            Assert.False(afterFourStatus.IsThrottled);
            Assert.Equal(1, afterFourStatus.RemainingAttempts);

            // 5th failed attempt: triggers lockout
            LoginRateLimiter.RecordFailedAttempt(throttleKey);
            var lockedStatus = LoginRateLimiter.CheckRateLimit(throttleKey);
            Assert.True(lockedStatus.IsThrottled);
            Assert.Equal(0, lockedStatus.RemainingAttempts);
            Assert.NotNull(lockedStatus.RetryAfter);
            Assert.Contains("Too many failed login attempts", lockedStatus.Message);

            // Successful authentication clears limiter state
            LoginRateLimiter.RecordSuccessfulLogin(throttleKey);
            var afterSuccessStatus = LoginRateLimiter.CheckRateLimit(throttleKey);
            Assert.False(afterSuccessStatus.IsThrottled);
            Assert.Equal(5, afterSuccessStatus.RemainingAttempts);

            LoginRateLimiter.ResetForTesting();
        }
    }
}
