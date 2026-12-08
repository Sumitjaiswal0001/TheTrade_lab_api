using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;
using System.Web.Http.Filters;
using Project;
using Project.Security;

namespace ProjectAPI.Security
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public class JwtAuthenticationAttribute : Attribute, IAuthenticationFilter
    {
        public bool AllowMultiple => false;

        public Task AuthenticateAsync(HttpAuthenticationContext context, CancellationToken cancellationToken)
        {
            var request = context.Request;
            var authHeader = request.Headers.Authorization;

            if (authHeader == null || !string.Equals(authHeader.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(authHeader.Parameter))
            {
                context.ErrorResult = new AuthenticationFailureResult("Missing or invalid Authorization header. Expected 'Bearer <token>'.", request, HttpStatusCode.Unauthorized);
                return Task.FromResult(0);
            }

            string rawToken = authHeader.Parameter;
            string signingKey;
            try
            {
                signingKey = AuthTokenService.GetSigningKey();
            }
            catch (Exception)
            {
                context.ErrorResult = new AuthenticationFailureResult("Authentication server signing configuration is invalid or missing.", request, HttpStatusCode.InternalServerError);
                return Task.FromResult(0);
            }

            if (!AuthTokenService.ValidateToken(rawToken, signingKey, out AuthClaims claims, out string failureReason))
            {
                context.ErrorResult = new AuthenticationFailureResult(failureReason ?? "Invalid token.", request, HttpStatusCode.Unauthorized);
                return Task.FromResult(0);
            }

            // Verify account status in database to ensure deactivated users are immediately revoked
            using (var authDb = new MamtaNetralayEntities())
            {
                var staffLogin = authDb.StaffLogins.FirstOrDefault(s => s.StaffLoginId == claims.StaffLoginId);
                if (staffLogin == null)
                {
                    context.ErrorResult = new AuthenticationFailureResult("User account not found.", request, HttpStatusCode.Unauthorized);
                    return Task.FromResult(0);
                }

                if (staffLogin.Status != (byte)Status.Active)
                {
                    context.ErrorResult = new AuthenticationFailureResult("User account is inactive.", request, HttpStatusCode.Unauthorized);
                    return Task.FromResult(0);
                }

                // Hydrate active roles directly from database to reflect real-time permission changes,
                // joining with Role to ensure only roles with active status (Status == 1) are included
                var activeRoles = (from slr in authDb.StaffLoginRoles
                                   join r in authDb.Roles on slr.RoleId equals r.RoleId
                                   where slr.StaffLoginId == staffLogin.StaffLoginId && r.Status == (byte)Status.Active
                                   select slr.RoleId)
                                  .ToList();

                var claimList = new List<Claim>
                {
                    new Claim(ClaimTypes.NameIdentifier, staffLogin.StaffLoginId.ToString()),
                    new Claim(ClaimTypes.Name, staffLogin.UserName ?? string.Empty),
                    new Claim("StaffId", staffLogin.StaffId.ToString())
                };

                foreach (var roleId in activeRoles)
                {
                    claimList.Add(new Claim(ClaimTypes.Role, roleId.ToString()));
                }

                var identity = new ClaimsIdentity(claimList, "Bearer");
                var principal = new ClaimsPrincipal(identity);

                context.Principal = principal;
                if (HttpContext.Current != null)
                {
                    HttpContext.Current.User = principal;
                }
                Thread.CurrentPrincipal = principal;
            }

            return Task.FromResult(0);
        }

        public Task ChallengeAsync(HttpAuthenticationChallengeContext context, CancellationToken cancellationToken)
        {
            var challenge = new AuthenticationHeaderValue("Bearer");
            context.Result = new AddChallengeOnUnauthorizedResult(challenge, context.Result);
            return Task.FromResult(0);
        }
    }

    public class AuthenticationFailureResult : IHttpActionResult
    {
        public string ReasonPhrase { get; }
        public HttpRequestMessage Request { get; }
        public HttpStatusCode StatusCode { get; }

        public AuthenticationFailureResult(string reasonPhrase, HttpRequestMessage request, HttpStatusCode statusCode = HttpStatusCode.Unauthorized)
        {
            ReasonPhrase = reasonPhrase;
            Request = request;
            StatusCode = statusCode;
        }

        public Task<HttpResponseMessage> ExecuteAsync(CancellationToken cancellationToken)
        {
            var response = Request.CreateResponse(StatusCode, new
            {
                Message = ReasonPhrase,
                StatusCode = (int)StatusCode
            });

            if (StatusCode == HttpStatusCode.Unauthorized)
            {
                response.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Bearer", "error=\"invalid_token\", error_description=\"" + ReasonPhrase + "\""));
            }

            return Task.FromResult(response);
        }
    }

    public class AddChallengeOnUnauthorizedResult : IHttpActionResult
    {
        public AuthenticationHeaderValue Challenge { get; }
        public IHttpActionResult InnerResult { get; }

        public AddChallengeOnUnauthorizedResult(AuthenticationHeaderValue challenge, IHttpActionResult innerResult)
        {
            Challenge = challenge;
            InnerResult = innerResult;
        }

        public async Task<HttpResponseMessage> ExecuteAsync(CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await InnerResult.ExecuteAsync(cancellationToken);

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                if (!response.Headers.WwwAuthenticate.Any(h => h.Scheme == Challenge.Scheme))
                {
                    response.Headers.WwwAuthenticate.Add(Challenge);
                }
            }

            return response;
        }
    }

    public static class ApiUserHelper
    {
        public static int GetCurrentStaffLoginId(IPrincipal user)
        {
            var claimsPrincipal = user as ClaimsPrincipal;
            if (claimsPrincipal != null)
            {
                var claim = claimsPrincipal.FindFirst(ClaimTypes.NameIdentifier);
                if (claim != null && int.TryParse(claim.Value, out int id))
                {
                    return id;
                }
            }
            return 0;
        }

        public static bool IsSuperAdmin(IPrincipal user)
        {
            var claimsPrincipal = user as ClaimsPrincipal;
            if (claimsPrincipal != null)
            {
                // Role 1 is SuperAdmin
                return claimsPrincipal.HasClaim(ClaimTypes.Role, "1");
            }
            return false;
        }
    }
}
