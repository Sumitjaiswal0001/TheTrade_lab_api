using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Web.Http.Controllers;

namespace ProjectAPI.Security
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
    public class AuthorizeRolesAttribute : System.Web.Http.AuthorizeAttribute
    {
        private readonly int[] _allowedRoles;

        public AuthorizeRolesAttribute(params int[] roles)
        {
            _allowedRoles = roles;
        }

        protected override bool IsAuthorized(HttpActionContext actionContext)
        {
            var principal = actionContext.RequestContext.Principal as ClaimsPrincipal;
            if (principal == null || !principal.Identity.IsAuthenticated)
            {
                return false;
            }

            if (_allowedRoles == null || _allowedRoles.Length == 0)
            {
                return true;
            }

            foreach (var role in _allowedRoles)
            {
                if (principal.HasClaim(ClaimTypes.Role, role.ToString()))
                {
                    return true;
                }
            }

            return false;
        }

        protected override void HandleUnauthorizedRequest(HttpActionContext actionContext)
        {
            var principal = actionContext.RequestContext.Principal;
            if (principal != null && principal.Identity != null && principal.Identity.IsAuthenticated)
            {
                actionContext.Response = actionContext.Request.CreateResponse(
                    HttpStatusCode.Forbidden,
                    new { Message = "Access Denied: You do not possess the required role permissions.", StatusCode = 403 }
                );
            }
            else
            {
                actionContext.Response = actionContext.Request.CreateResponse(
                    HttpStatusCode.Unauthorized,
                    new { Message = "Unauthorized: Authentication required.", StatusCode = 401 }
                );
            }
        }
    }
}
