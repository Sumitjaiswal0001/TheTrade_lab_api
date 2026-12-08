using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace Project.Security
{
    [DataContract]
    public class AuthClaims
    {
        [DataMember(Name = "sub")]
        public int StaffLoginId { get; set; }

        [DataMember(Name = "staffId")]
        public int StaffId { get; set; }

        [DataMember(Name = "name")]
        public string UserName { get; set; }

        [DataMember(Name = "roles")]
        public List<int> RoleIds { get; set; } = new List<int>();

        [DataMember(Name = "iss")]
        public string Issuer { get; set; } = "MyTradeLab";

        [DataMember(Name = "iat")]
        public long IssuedAt { get; set; }

        [DataMember(Name = "exp")]
        public long ExpiresAt { get; set; }
    }

    [DataContract]
    internal class AuthTokenHeader
    {
        [DataMember(Name = "alg")]
        public string Algorithm { get; set; } = "HS256";

        [DataMember(Name = "typ")]
        public string Type { get; set; } = "JWT";
    }

    public static class AuthTokenService
    {
        public static string GetSigningKey()
        {
            string envKey = SecretConfigurationResolver.GetSecret("MYTRADELAB_AUTH_SIGNING_KEY", "AuthTokenSigningKey");
            if (!string.IsNullOrWhiteSpace(envKey) && envKey.Trim().Length >= 32)
            {
                return envKey.Trim();
            }

            throw new InvalidOperationException("Auth token signing key is missing, weak, or misconfigured. A cryptographically random secret of at least 32 characters (256 bits) must be configured in environment variable MYTRADELAB_AUTH_SIGNING_KEY or Web.config appSettings AuthTokenSigningKey.");
        }

        public static string GenerateToken(AuthClaims claims, string secretKey)
        {
            if (claims == null)
                throw new ArgumentNullException(nameof(claims));
            if (string.IsNullOrWhiteSpace(secretKey) || secretKey.Trim().Length < 32)
                throw new ArgumentException("Signing key must be at least 32 characters (256 bits).", nameof(secretKey));

            var header = new AuthTokenHeader();
            string headerJson = SerializeJson(header);
            string payloadJson = SerializeJson(claims);

            string headerEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
            string payloadEncoded = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));

            string unsignedToken = $"{headerEncoded}.{payloadEncoded}";
            byte[] signatureBytes = ComputeHmacSha256(Encoding.UTF8.GetBytes(unsignedToken), Encoding.UTF8.GetBytes(secretKey));
            string signatureEncoded = Base64UrlEncode(signatureBytes);

            return $"{unsignedToken}.{signatureEncoded}";
        }

        public static bool ValidateToken(string rawToken, string secretKey, out AuthClaims claims, out string failureReason)
        {
            claims = null;
            failureReason = null;

            if (string.IsNullOrWhiteSpace(rawToken))
            {
                failureReason = "Token is empty.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(secretKey) || secretKey.Trim().Length < 32)
            {
                failureReason = "Invalid server signing configuration. Key must be at least 32 characters.";
                return false;
            }

            string[] parts = rawToken.Split('.');
            if (parts.Length != 3)
            {
                failureReason = "Malformed token format. Expected 3 segments.";
                return false;
            }

            string headerEncoded = parts[0];
            string payloadEncoded = parts[1];
            string signatureEncoded = parts[2];

            // 1. Verify cryptographic signature
            string unsignedToken = $"{headerEncoded}.{payloadEncoded}";
            byte[] expectedSignatureBytes = ComputeHmacSha256(Encoding.UTF8.GetBytes(unsignedToken), Encoding.UTF8.GetBytes(secretKey));

            byte[] providedSignatureBytes;
            try
            {
                providedSignatureBytes = Base64UrlDecode(signatureEncoded);
            }
            catch
            {
                failureReason = "Invalid signature encoding.";
                return false;
            }

            if (!FixedTimeEquals(expectedSignatureBytes, providedSignatureBytes))
            {
                failureReason = "Cryptographic signature validation failed. Token may be tampered.";
                return false;
            }

            // 2. Validate header algorithm
            try
            {
                byte[] headerBytes = Base64UrlDecode(headerEncoded);
                string headerJson = Encoding.UTF8.GetString(headerBytes);
                var header = DeserializeJson<AuthTokenHeader>(headerJson);
                if (header == null || header.Algorithm != "HS256")
                {
                    failureReason = "Unsupported token algorithm.";
                    return false;
                }
            }
            catch
            {
                failureReason = "Failed to parse token header.";
                return false;
            }

            // 3. Deserialize claims payload
            try
            {
                byte[] payloadBytes = Base64UrlDecode(payloadEncoded);
                string payloadJson = Encoding.UTF8.GetString(payloadBytes);
                claims = DeserializeJson<AuthClaims>(payloadJson);
                if (claims == null)
                {
                    failureReason = "Token payload is empty or invalid.";
                    return false;
                }
            }
            catch
            {
                failureReason = "Failed to deserialize token claims payload.";
                return false;
            }

            // 4. Validate issuer
            if (!string.Equals(claims.Issuer, "MyTradeLab", StringComparison.Ordinal))
            {
                claims = null;
                failureReason = "Invalid token issuer.";
                return false;
            }

            // 5. Validate expiration with 60s clock skew tolerance
            long currentUnixTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (claims.ExpiresAt <= (currentUnixTime - 60))
            {
                long expiredTime = claims.ExpiresAt;
                claims = null;
                failureReason = $"Token expired at {expiredTime} (current time {currentUnixTime}).";
                return false;
            }

            // 6. Validate identity claim presence
            if (claims.StaffLoginId <= 0)
            {
                claims = null;
                failureReason = "Token does not contain a valid user identity claim (sub).";
                return false;
            }

            return true;
        }

        private static byte[] ComputeHmacSha256(byte[] data, byte[] key)
        {
            using (var hmac = new HMACSHA256(key))
            {
                return hmac.ComputeHash(data);
            }
        }

        private static bool FixedTimeEquals(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;

            int diff = 0;
            for (int i = 0; i < a.Length; i++)
            {
                diff |= a[i] ^ b[i];
            }
            return diff == 0;
        }

        public static string Base64UrlEncode(byte[] input)
        {
            if (input == null || input.Length == 0)
                return string.Empty;

            string base64 = Convert.ToBase64String(input);
            return base64.Split('=')[0]
                .Replace('+', '-')
                .Replace('/', '_');
        }

        public static byte[] Base64UrlDecode(string input)
        {
            if (string.IsNullOrEmpty(input))
                return new byte[0];

            string base64 = input
                .Replace('-', '+')
                .Replace('_', '/');

            switch (base64.Length % 4)
            {
                case 2: base64 += "=="; break;
                case 3: base64 += "="; break;
            }

            return Convert.FromBase64String(base64);
        }

        private static string SerializeJson<T>(T obj)
        {
            using (var ms = new MemoryStream())
            {
                var serializer = new DataContractJsonSerializer(typeof(T));
                serializer.WriteObject(ms, obj);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static T DeserializeJson<T>(string json)
        {
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var serializer = new DataContractJsonSerializer(typeof(T));
                return (T)serializer.ReadObject(ms);
            }
        }
    }
}
