Add-Type -Path 'D:\code\MyTradeLab\api\Project\bin\Debug\Project.dll'
Add-Type -Path 'D:\code\MyTradeLab\api\ProjectAPI\bin\ProjectAPI.dll'

[System.Environment]::SetEnvironmentVariable('DELTA_CREDENTIAL_KEY', 'MyTradeLab_SecretSigningKey_2026_SecureAuthentication_HMACSHA256')

$reqObj = @{
    TradingAccountId = 0
} | ConvertTo-Json

$encrypted = [Project.CryptoJs]::Encrypt($reqObj, [Project.CryptoJs]::key, [Project.CryptoJs]::iv)
$reqModel = New-Object Project.RequestModel
$reqModel.request = $encrypted

$ctrl = New-Object ProjectAPI.Controllers.api.AnalyticsController
$ctrl.Request = New-Object System.Net.Http.HttpRequestMessage
$ctrl.Configuration = New-Object System.Web.Http.HttpConfiguration

# Set user principal
$identity = New-Object System.Security.Claims.ClaimsIdentity
$identity.AddClaim((New-Object System.Security.Claims.Claim('http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier', '1')))
$identity.AddClaim((New-Object System.Security.Claims.Claim('http://schemas.microsoft.com/ws/2008/06/identity/claims/role', '1')))
$ctrl.User = New-Object System.Security.Claims.ClaimsPrincipal($identity)

try {
    $resp = $ctrl.DashboardMetrics($reqModel)
    $content = $resp.Content.ReadAsStringAsync().Result
    Write-Output "Status: $($resp.StatusCode)"
    Write-Output "Content: $content"
} catch {
    Write-Output "Exception: $($_.Exception.Message)"
}
