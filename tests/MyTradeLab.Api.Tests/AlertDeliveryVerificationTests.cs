using System;
using System.Linq;
using System.Threading.Tasks;
using ProjectAPI.Services.Alerts;
using Xunit;

namespace MyTradeLab.Api.Tests
{
    public class AlertDeliveryVerificationTests
    {
        private readonly AlertNotificationDispatcherService _dispatcher = AlertNotificationDispatcherService.Instance;

        [Fact]
        public async Task DispatchAlert_InAppChannel_AlwaysDeliversOnTrigger()
        {
            string alertId = "test_alert_" + Guid.NewGuid().ToString("N");
            var prefs = new AlertNotificationPreferences
            {
                BrowserNotification = false,
                EmailEnabled = false,
                TelegramEnabled = false
            };

            var result = await _dispatcher.DispatchAlertAsync(
                alertId, "XAUUSD", 2650.50m, "Price crossed above 2650.00", prefs);

            Assert.False(result.IsDeduplicated);
            var inApp = result.Deliveries.FirstOrDefault(d => d.Channel == AlertChannel.InApp);
            Assert.NotNull(inApp);
            Assert.Equal(DeliveryStatus.Delivered, inApp.Status);
        }

        [Fact]
        public async Task DispatchAlert_BrowserNotificationChannel_DeliversWhenEnabled()
        {
            string alertId = "test_alert_" + Guid.NewGuid().ToString("N");
            var prefs = new AlertNotificationPreferences
            {
                BrowserNotification = true,
                SoundEnabled = true
            };

            var result = await _dispatcher.DispatchAlertAsync(
                alertId, "EURUSD", 1.0850m, "Price crossed below 1.0850", prefs);

            var browser = result.Deliveries.FirstOrDefault(d => d.Channel == AlertChannel.BrowserNotification);
            Assert.NotNull(browser);
            Assert.Equal(DeliveryStatus.Delivered, browser.Status);
            Assert.Contains("SoundEnabled=True", browser.Details);
        }

        [Fact]
        public async Task DispatchAlert_BrowserNotificationChannel_SkippedWhenDisabledInPreferences()
        {
            string alertId = "test_alert_" + Guid.NewGuid().ToString("N");
            var prefs = new AlertNotificationPreferences
            {
                BrowserNotification = false
            };

            var result = await _dispatcher.DispatchAlertAsync(
                alertId, "EURUSD", 1.0850m, "Price crossed below 1.0850", prefs);

            var browser = result.Deliveries.FirstOrDefault(d => d.Channel == AlertChannel.BrowserNotification);
            Assert.NotNull(browser);
            Assert.Equal(DeliveryStatus.SkippedDisabled, browser.Status);
        }

        [Fact]
        public async Task DispatchAlert_DeduplicationWindow_SuppressesImmediateDuplicateTrigger()
        {
            string alertId = "test_dedup_" + Guid.NewGuid().ToString("N");
            var prefs = new AlertNotificationPreferences();

            // First trigger
            var result1 = await _dispatcher.DispatchAlertAsync(
                alertId, "BTCUSD", 95000m, "Price crossed 95000", prefs);
            Assert.False(result1.IsDeduplicated);

            // Second immediate trigger with same price
            var result2 = await _dispatcher.DispatchAlertAsync(
                alertId, "BTCUSD", 95000m, "Price crossed 95000", prefs);
            Assert.True(result2.IsDeduplicated);
            Assert.Contains(result2.Deliveries, d => d.Status == DeliveryStatus.Deduplicated);
        }

        [Fact]
        public async Task DispatchAlert_EmailChannel_WhenUnconfigured_HonestlyReportsUnconfigured()
        {
            string alertId = "test_email_" + Guid.NewGuid().ToString("N");
            var prefs = new AlertNotificationPreferences
            {
                EmailEnabled = true,
                EmailAddress = "trader@example.com"
            };

            var result = await _dispatcher.DispatchAlertAsync(
                alertId, "XAUUSD", 2650m, "Test trigger", prefs);

            var emailDelivery = result.Deliveries.FirstOrDefault(d => d.Channel == AlertChannel.Email);
            Assert.NotNull(emailDelivery);
            // In dev/test environment without SmtpHost, it MUST honestly report Unconfigured or Failed, never false Delivered
            Assert.True(emailDelivery.Status == DeliveryStatus.Unconfigured || emailDelivery.Status == DeliveryStatus.Failed);
        }

        [Fact]
        public async Task DispatchAlert_TelegramChannel_WhenUnconfigured_HonestlyReportsUnconfigured()
        {
            string alertId = "test_tg_" + Guid.NewGuid().ToString("N");
            var prefs = new AlertNotificationPreferences
            {
                TelegramEnabled = true,
                TelegramChatId = "123456789"
            };

            var result = await _dispatcher.DispatchAlertAsync(
                alertId, "XAUUSD", 2650m, "Test trigger", prefs);

            var tgDelivery = result.Deliveries.FirstOrDefault(d => d.Channel == AlertChannel.Telegram);
            Assert.NotNull(tgDelivery);
            Assert.True(tgDelivery.Status == DeliveryStatus.Unconfigured || tgDelivery.Status == DeliveryStatus.Failed);
        }
    }
}
