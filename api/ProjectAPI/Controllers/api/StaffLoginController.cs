using Newtonsoft.Json;
using Project;
using ProjectAPI.Security;
using Project.Security;
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Dynamic;
using System.Linq;
using System.Web;
using System.Web.Http;
using System.Data.Entity.Migrations;

namespace ProjectAPI.Controllers.api
{
    [RoutePrefix("api/StaffLogin")]

    public class StaffLoginController : ApiController
    {
        [HttpPost]
        [Route("StaffLoginList")]
        [JwtAuthentication]
        [AuthorizeRoles(1)]
        public ExpandoObject StaffLoginList(RequestModel requestModel)
        {
            dynamic response = new ExpandoObject();
            try
            {
                MamtaNetralayEntities dbContext = new MamtaNetralayEntities();
                string AppKey = HttpContext.Current.Request.Headers["AppKey"];
                AppData.CheckAppKey(dbContext, AppKey, (byte)KeyFor.Admin);
                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                StaffLogin model = JsonConvert.DeserializeObject<StaffLogin>(decryptData);

                var list = (from d1 in dbContext.StaffLogins
                            join d2 in dbContext.Staffs on d1.StaffId equals d2.StaffId
                            join s1 in dbContext.StaffLoginRoles on d1.StaffLoginId equals s1.StaffLoginId into subStaffLoginRole
                            where (model.StaffLoginId == d1.StaffLoginId || model.StaffLoginId == 0)
                            && (model.Status == d1.Status || model.Status == 0)
                            select new
                            {
                                d1.StaffLoginId,
                                d1.StaffId,
                                d2.StaffName,
                                d1.UserName,
                                d1.Status,
                                StaffLoginRoleList = (from m1 in subStaffLoginRole
                                                     join m2 in dbContext.Roles on m1.RoleId equals m2.RoleId
                                                     select new { m1.RoleId, m1.StaffLoginRoleId, m2.RoleTitle }).ToList(),
                            }).ToList();

                response.StaffLoginList = list;
                response.Message = ConstantData.SuccessMessage;
            }
            catch (Exception ex)
            {
                response.Message = ex.Message;
            }
            return response;
        }

        public class SaveStaffLoginModel
        {
            public StaffLogin StaffLogin { get; set; }
            public List<StaffLoginRole> StaffLoginRoleList { get; set; }
            public int StaffLoginId { get; set; }
        }

        [HttpPost]
        [Route("SaveStaffLogin")]
        [JwtAuthentication]
        [AuthorizeRoles(1)]
        public ExpandoObject SaveStaffLogin(RequestModel requestModel)
        {
            dynamic response = new ExpandoObject();
            using (var dbContext = new MamtaNetralayEntities())
            using (var transaction = dbContext.Database.BeginTransaction())
            {
                try
                {
                    string AppKey = HttpContext.Current.Request.Headers["AppKey"];
                    AppData.CheckAppKey(dbContext, AppKey, (byte)KeyFor.Admin);
                    var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                    SaveStaffLoginModel obj = JsonConvert.DeserializeObject<SaveStaffLoginModel>(decryptData);

                    var model = obj.StaffLogin;
                    StaffLogin StaffLogin = null;

                    // Remove existing roles first to avoid FK conflicts
                    var existingRoles = dbContext.StaffLoginRoles.Where(x => x.StaffLoginId == model.StaffLoginId).ToList();
                    dbContext.StaffLoginRoles.RemoveRange(existingRoles);
                    dbContext.SaveChanges();  // Save deletion before inserting

                    if (model.StaffLoginId > 0)
                    {
                        StaffLogin = dbContext.StaffLogins.FirstOrDefault(x => x.StaffLoginId == model.StaffLoginId);
                        var callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                        StaffLogin.UpdatedBy = callerId > 0 ? callerId : obj.StaffLoginId;
                        StaffLogin.UpdatedDate = DateTime.Now;
                    }
                    else
                    {
                        StaffLogin = new StaffLogin();
                        var callerId2 = ApiUserHelper.GetCurrentStaffLoginId(User);
                        StaffLogin.CreatedBy = callerId2 > 0 ? callerId2 : obj.StaffLoginId;
                        StaffLogin.CreatedDate = DateTime.Now;
                    }

                    StaffLogin.StaffId = model.StaffId;
                    StaffLogin.UserName = model.UserName;
                    if (!string.IsNullOrEmpty(model.LoginPassword))
                    {
                        StaffLogin.LoginPassword = PasswordSecurityService.HashPassword(model.LoginPassword);
                    }
                    StaffLogin.Status = model.Status;

                    dbContext.StaffLogins.AddOrUpdate(StaffLogin);
                    dbContext.SaveChanges();  // Ensure ID is available

                    dbContext.Entry(StaffLogin).Reload();  // Reload to get StaffLoginId

                    // Insert new roles
                    obj.StaffLoginRoleList.ForEach(role =>
                    {
                        if (role.StaffLoginRoleId == null)
                            role.StaffLoginRoleId = 0;

                        StaffLoginRole StaffLoginRole = new StaffLoginRole
                        {
                            StaffLoginId = StaffLogin.StaffLoginId,
                            RoleId = role.RoleId,
                            UpdatedBy = (ApiUserHelper.GetCurrentStaffLoginId(User) > 0 ? ApiUserHelper.GetCurrentStaffLoginId(User) : obj.StaffLoginId),
                            UpdatedDate = DateTime.Now
                        };

                        dbContext.StaffLoginRoles.Add(StaffLoginRole);
                    });

                    dbContext.SaveChanges();  // Save all role changes
                    transaction.Commit();  // Commit transaction before saving changes

                    response.Message = ConstantData.SuccessMessage;
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    response.Message = "An error occurred while saving the staff login.";
                }
            }
            return response;
        }


        [HttpPost]
        [Route("saveStaffLogins")]
        [JwtAuthentication]
        [AuthorizeRoles(1)]
        public ExpandoObject SaveStaffLogins(RequestModel requestModel)
        {
            dynamic response = new ExpandoObject();
            MamtaNetralayEntities dbContext = new MamtaNetralayEntities();
            DbTransaction transaction = null;
            int y = 0;
            try
            {
                transaction = dbContext.Database.Connection.BeginTransaction();
                string AppKey = HttpContext.Current.Request.Headers["AppKey"];
                AppData.CheckAppKey(dbContext, AppKey, (byte)KeyFor.Admin);
                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                SaveStaffLoginModel obj = JsonConvert.DeserializeObject<SaveStaffLoginModel>(decryptData);

                var model = obj.StaffLogin;
                StaffLogin StaffLogin = null;
                if (model.StaffLoginId > 0)
                {
                    StaffLogin = dbContext.StaffLogins.Where(x => x.StaffLoginId == model.StaffLoginId).First();
                    StaffLogin.UpdatedBy = obj.StaffLoginId;
                    StaffLogin.UpdatedDate = DateTime.Now;
                }
                else
                {
                    StaffLogin = new StaffLogin();
                    StaffLogin.CreatedBy = obj.StaffLoginId;
                    StaffLogin.CreatedDate = DateTime.Now;
                }
                StaffLogin.StaffId = model.StaffId;
                StaffLogin.UserName = model.UserName;
                if (!string.IsNullOrEmpty(model.LoginPassword))
                {
                    StaffLogin.LoginPassword = PasswordSecurityService.HashPassword(model.LoginPassword);
                }
                StaffLogin.Status = model.Status;
                if (StaffLogin.StaffLoginId == 0)
                    dbContext.StaffLogins.Add(StaffLogin);
                dbContext.SaveChanges();

                var deleteRole = dbContext.StaffLoginRoles.Where(x => x.StaffLoginId == StaffLogin.StaffLoginId && !obj.StaffLoginRoleList.Select(z => z.StaffLoginRoleId).Contains(x.StaffLoginRoleId));
                dbContext.StaffLoginRoles.RemoveRange(deleteRole);
                dbContext.SaveChanges();

                obj.StaffLoginRoleList.ForEach(role =>
                {
                    StaffLoginRole StaffLoginRole = null;
                    if (role.StaffLoginRoleId > 0)
                    {
                        StaffLoginRole = dbContext.StaffLoginRoles.Where(x => x.StaffLoginRoleId == role.StaffLoginRoleId).First();
                        StaffLoginRole.UpdatedBy = obj.StaffLoginId;
                        StaffLoginRole.UpdatedDate = DateTime.Now;
                    }
                    else
                        StaffLoginRole = new StaffLoginRole();
                    StaffLoginRole.StaffLoginId = StaffLogin.StaffLoginId;
                    StaffLoginRole.RoleId = role.RoleId;

                    if (StaffLoginRole.StaffLoginRoleId == 0)
                        dbContext.StaffLoginRoles.Add(StaffLoginRole);
                    dbContext.SaveChanges();
                });


                transaction.Commit();
                y = 1;
                response.Message = ConstantData.SuccessMessage;

            }
            catch (Exception ex)
            {
                if (y != 1)
                    transaction.Rollback();
                response.Message = ex.Message;
            }
            finally
            {
                if (null != dbContext.Database.Connection)
                    dbContext.Database.Connection.Close();
            }
            return response;
        }

        [HttpPost]
        [Route("deleteStaffLogin")]
        [JwtAuthentication]
        [AuthorizeRoles(1)]
        public ExpandoObject DeleteStaffLogin(RequestModel requestModel)
        {
            dynamic response = new ExpandoObject();
            try
            {
                MamtaNetralayEntities dbContext = new MamtaNetralayEntities();
                string AppKey = HttpContext.Current.Request.Headers["AppKey"];
                AppData.CheckAppKey(dbContext, AppKey, (byte)KeyFor.Admin);
                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                StaffLogin model = JsonConvert.DeserializeObject<StaffLogin>(decryptData);

                var StaffLogin = dbContext.StaffLogins.Where(x => x.StaffLoginId == model.StaffLoginId).First();
                dbContext.StaffLogins.Remove(StaffLogin);
                dbContext.SaveChanges();
                response.Message = ConstantData.SuccessMessage;
            }
            catch (Exception ex)
            {
                if (ex.Message.Contains("FK"))
                    response.Message = "This record is in use.so can't delete.";
                else
                    response.Message = ex.Message;
            }
            return response;
        }

        public class RegisterRequestModel
        {
            public string UserName { get; set; }
            public string Email { get; set; }
            public string Password { get; set; }
            public string FullName { get; set; }
        }

        [HttpPost]
        [Route("Register")]
        public ExpandoObject Register(RequestModel requestModel)
        {
            dynamic response = new ExpandoObject();
            string clientIp = HttpContext.Current != null ? HttpContext.Current.Request.ServerVariables["REMOTE_ADDR"] : "unknown";
            string throttleKey = "reg_ip:" + clientIp;
            var rateLimit = LoginRateLimiter.CheckRateLimit(throttleKey);
            if (rateLimit.IsThrottled)
            {
                response.Message = rateLimit.Message;
                response.IsThrottled = true;
                return response;
            }

            using (var dbContext = new MamtaNetralayEntities())
            using (var transaction = dbContext.Database.BeginTransaction())
            {
                try
                {
                    string AppKey = HttpContext.Current.Request.Headers["AppKey"];
                    AppData.CheckAppKey(dbContext, AppKey, (byte)KeyFor.Admin);

                    var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                    var model = JsonConvert.DeserializeObject<RegisterRequestModel>(decryptData);

                    if (model == null || string.IsNullOrWhiteSpace(model.UserName) || string.IsNullOrWhiteSpace(model.Password))
                    {
                        throw new Exception("Username and password are required.");
                    }

                    string userName = model.UserName.Trim();
                    if (userName.Length < 3 || userName.Length > 50)
                    {
                        throw new Exception("Username must be between 3 and 50 characters.");
                    }

                    if (model.Password.Length < 6)
                    {
                        throw new Exception("Password must be at least 6 characters.");
                    }

                    bool exists = dbContext.StaffLogins.Any(u => u.UserName.ToLower() == userName.ToLower());
                    if (exists)
                    {
                        throw new Exception("Username is already taken.");
                    }

                    var staff = new Staff
                    {
                        StaffName = !string.IsNullOrWhiteSpace(model.FullName) ? model.FullName.Trim() : userName,
                        StaffCode = "TRD" + Guid.NewGuid().ToString("N").Substring(0, 8).ToUpper(),
                        DesignationId = 1,
                        DepartmentId = 1,
                        StaffType = 1,
                        MobileNo = "0000000000",
                        JoinDate = DateTime.Now,
                        DOB = new DateTime(1990, 1, 1),
                        Email = !string.IsNullOrWhiteSpace(model.Email) ? model.Email.Trim() : null,
                        Status = (byte)Status.Active,
                        CreatedDate = DateTime.Now
                    };
                    dbContext.Staffs.Add(staff);
                    dbContext.SaveChanges();

                    var staffLogin = new StaffLogin
                    {
                        StaffId = staff.StaffId,
                        UserName = userName,
                        LoginPassword = PasswordSecurityService.HashPassword(model.Password),
                        Status = (byte)Status.Active,
                        CreatedDate = DateTime.Now
                    };
                    dbContext.StaffLogins.Add(staffLogin);
                    dbContext.SaveChanges();

                    var role = new StaffLoginRole
                    {
                        StaffLoginId = staffLogin.StaffLoginId,
                        RoleId = 2
                    };
                    dbContext.StaffLoginRoles.Add(role);
                    dbContext.SaveChanges();

                    transaction.Commit();

                    var signingKey = Project.Security.AuthTokenService.GetSigningKey();
                    int lifetimeMinutes = 1440;
                    var claims = new Project.Security.AuthClaims
                    {
                        StaffLoginId = staffLogin.StaffLoginId,
                        StaffId = staff.StaffId,
                        UserName = staffLogin.UserName,
                        RoleIds = new List<int> { 2 },
                        IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                        ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(lifetimeMinutes).ToUnixTimeSeconds(),
                        Issuer = "MyTradeLab"
                    };

                    response.Token = Project.Security.AuthTokenService.GenerateToken(claims, signingKey);
                    response.ExpiresIn = lifetimeMinutes * 60;
                    response.UserDetail = new
                    {
                        staffLogin.StaffLoginId,
                        staff.StaffId,
                        staff.StaffName,
                        staffLogin.UserName,
                        RoleId = 2
                    };
                    LoginRateLimiter.RecordSuccessfulLogin(throttleKey);
                    response.Message = ConstantData.SuccessMessage;
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    response.Message = ex.Message;
                }
            }
            return response;
        }

        [Route("StaffLogin")]
        public ExpandoObject StaffLogin(RequestModel requestModel)
        {
            dynamic response = new ExpandoObject();
            string clientIp = HttpContext.Current?.Request?.ServerVariables["REMOTE_ADDR"] ?? "unknown";
            string throttleKey = $"login_ip:{clientIp}";
            var rateLimit = LoginRateLimiter.CheckRateLimit(throttleKey);
            if (rateLimit.IsThrottled)
            {
                response.Message = rateLimit.Message;
                response.IsThrottled = true;
                return response;
            }

            MamtaNetralayEntities dbContext = new MamtaNetralayEntities();
            LoginLog loginLog = new LoginLog();
            try
            {
                string AppKey = HttpContext.Current.Request.Headers["AppKey"];
                AppData.CheckAppKey(dbContext, AppKey, (byte)KeyFor.Admin);
                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                StaffLogin model = JsonConvert.DeserializeObject<StaffLogin>(decryptData);

                loginLog.IPAddress = clientIp;
                if (HttpContext.Current.Request.Browser.IsMobileDevice)
                    loginLog.LoginDevice = "Mobile";
                else
                    loginLog.LoginDevice = "Computer";
                if (HttpContext.Current.Request.UrlReferrer != null)
                    loginLog.ReferrerUrl = HttpContext.Current.Request.UrlReferrer.ToString();
                else
                    loginLog.ReferrerUrl = "";


                HttpBrowserCapabilities bcr = HttpContext.Current.Request.Browser;
                loginLog.UserName = model.UserName;
                loginLog.LoginPassword = "";

                loginLog.ClientBrowser = (bcr != null && !string.IsNullOrEmpty(bcr.Browser)) ? bcr.Browser : "Browser";
                loginLog.LoginTime = DateTime.Now;
                loginLog.LastUpdatedOn = DateTime.Now;
                loginLog.LoginResult = (byte)LoginResult.Error;

                int countStaffLogin = (from e1 in dbContext.StaffLogins
                                       where (e1.UserName == model.UserName)
                                       select e1).Count();
                if (countStaffLogin <= 0)
                {
                    loginLog.LoginResult = (byte)LoginResult.WrongUserName;
                    throw new Exception("Invalid User Id or Password");
                }
                var employeeLogin = (from e1 in dbContext.StaffLogins
                                     where (e1.UserName == model.UserName)
                                     select e1).First();

                if (employeeLogin.Status == (byte)Status.Inactive)
                {
                    loginLog.LoginResult = (byte)LoginResult.AccountNotActive;
                    throw new Exception("Invalid User Id or Password");
                }
                if (!PasswordSecurityService.VerifyPassword(employeeLogin.LoginPassword, model.LoginPassword))
                {
                    loginLog.LoginResult = (byte)LoginResult.WrongPassword;
                    throw new Exception("Invalid User Id or Password");
                }

                loginLog.LoginResult = (byte)LoginResult.Successful;

                response.UserDetail = (from d1 in dbContext.StaffLogins
                                       join s1 in dbContext.Staffs on d1.StaffId equals s1.StaffId
                                       join d2 in dbContext.Designations on s1.DesignationId equals d2.DesignationId
                                       join d3 in dbContext.StaffLoginRoles on d1.StaffLoginId equals d3.StaffLoginId
                                       where d1.StaffLoginId == employeeLogin.StaffLoginId
                                       select new
                                       {
                                           d1.StaffLoginId,
                                           d1.StaffId,
                                           s1.StaffName,
                                           d1.UserName,
                                           d2.DesignationName,
                                           d3.RoleId
                                       }).First();
                var roles = dbContext.StaffLoginRoles.Where(r => r.StaffLoginId == employeeLogin.StaffLoginId).Select(r => r.RoleId).ToList();
                var signingKey = Project.Security.AuthTokenService.GetSigningKey();
                int lifetimeMinutes = 1440;
                var configMinutes = System.Configuration.ConfigurationManager.AppSettings["AuthTokenLifetimeMinutes"];
                if (!string.IsNullOrEmpty(configMinutes) && int.TryParse(configMinutes, out int m))
                {
                    lifetimeMinutes = m;
                }
                var claims = new Project.Security.AuthClaims
                {
                    StaffLoginId = employeeLogin.StaffLoginId,
                    StaffId = employeeLogin.StaffId,
                    UserName = employeeLogin.UserName,
                    RoleIds = roles,
                    IssuedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(lifetimeMinutes).ToUnixTimeSeconds(),
                    Issuer = "MyTradeLab"
                };
                response.Token = Project.Security.AuthTokenService.GenerateToken(claims, signingKey);
                response.ExpiresIn = lifetimeMinutes * 60;
                LoginRateLimiter.RecordSuccessfulLogin(throttleKey);
                response.Message = ConstantData.SuccessMessage;
            }
            catch (Exception ex)
            {
                LoginRateLimiter.RecordFailedAttempt(throttleKey);
                try
                {
                    dbContext.LoginLogs.Add(loginLog);
                    dbContext.SaveChanges();
                }
                catch (Exception logEx)
                {
                    System.Diagnostics.Trace.TraceWarning("Failed to persist LoginLog: " + logEx.Message);
                }
                response.Message = ex.Message;
            }
            return response;
        }

       

        [HttpPost]
        [Route("changePassword")]
        [JwtAuthentication]
        public ExpandoObject ChangePassword(RequestModel requestModel)
        {
            dynamic response = new ExpandoObject();
            try
            {
                MamtaNetralayEntities dbContext = new MamtaNetralayEntities();
                string AppKey = HttpContext.Current.Request.Headers["AppKey"];
                AppData.CheckAppKey(dbContext, AppKey, (byte)KeyFor.Admin);
                var decryptData = CryptoJs.Decrypt(requestModel.request, CryptoJs.key, CryptoJs.iv);
                ChangePasswordModel model = JsonConvert.DeserializeObject<ChangePasswordModel>(decryptData);

                int callerId = ApiUserHelper.GetCurrentStaffLoginId(User);
                bool isSuperAdmin = ApiUserHelper.IsSuperAdmin(User);
                if (callerId != model.Id && !isSuperAdmin)
                {
                    response.Message = "You are not authorized to change password for another user.";
                    return response;
                }

                StaffLogin StaffLogin = dbContext.StaffLogins.Where(x => x.StaffLoginId == model.Id).First();
                if (!PasswordSecurityService.VerifyPassword(StaffLogin.LoginPassword, model.CurrentPassword))
                    throw new Exception("Invalid Current password!!");
                //if (CryptoEngine.Encrypt(model.CurrentPassword) != StaffLogin.LoginPassword)
                //    throw new Exception("Invalid Current password!!");
                StaffLogin.UpdatedDate = DateTime.Now;
                StaffLogin.UpdatedBy = model.Id;
                StaffLogin.LoginPassword = PasswordSecurityService.HashPassword(model.NewPassword);
                dbContext.SaveChanges();

                response.Message = ConstantData.SuccessMessage;
            }
            catch (Exception ex)
            {
                response.Message = ex.Message;
            }
            return response;
        }
    }
}

