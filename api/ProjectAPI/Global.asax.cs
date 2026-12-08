using System;
using System.Collections.Generic;
using System.Linq;
using System.Web;
using System.Web.Http;
using System.Web.Mvc;
using System.Web.Optimization;
using System.Web.Routing;

namespace ProjectAPI
{
    public class WebApiApplication : System.Web.HttpApplication
    {
        protected void Application_Start()
        {
            // Enforce runtime invariant: MyTradeLab is strictly read-only and analytical (zero live broker execution)
            Project.ExecutionGuard.AssertExecutionProhibited();

            AreaRegistration.RegisterAllAreas();
            GlobalConfiguration.Configure(WebApiConfig.Register);
            FilterConfig.RegisterGlobalFilters(GlobalFilters.Filters);
            RouteConfig.RegisterRoutes(RouteTable.Routes);
            BundleConfig.RegisterBundles(BundleTable.Bundles);

            // Start free external cloud crypto WebSocket stream (Delta Exchange)
            ProjectAPI.Services.MarketDataService.StartDeltaWebSocketStream();

            // Start automated background synchronization for Delta Exchange
            ProjectAPI.Services.DeltaExchange.DeltaExchangeBackgroundPoller.Start();

            // Start autonomous background scheduler for Daily Performance Reports
            ProjectAPI.Services.Reporting.DailyReportBackgroundScheduler.Start();
        }

        protected void Application_End()
        {
            ProjectAPI.Services.Reporting.DailyReportBackgroundScheduler.Stop();
            ProjectAPI.Services.DeltaExchange.DeltaExchangeBackgroundPoller.Stop();
            ProjectAPI.Services.MarketDataService.StopDeltaWebSocketStream();
        }
    }
}
