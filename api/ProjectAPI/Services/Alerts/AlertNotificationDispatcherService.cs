using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Configuration;
using System.Net.Http;
using System.Net.Mail;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace ProjectAPI.Services.Alerts
{
    public enum AlertChannel
    {
        InApp,
        BrowserNotification,
        Email,
        Telegram
    }

    public enum DeliveryStatus
    {
        Delivered,
        Unconfigured,
        Failed,
        SkippedDisabled,
        Deduplicated
    }

    public class ChannelDeliveryResult
    {
        public AlertChannel Channel { get; set; }
        public DeliveryStatus Status { get; set; }
        public string Details { get; set; }
        public int AttemptCount { get; set; } = 1;
        public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    }

    public class AlertDispatchResult
    {
        public string AlertId { get; set; }
        public string Symbol { get; set; }
        public decimal TriggerPrice { get; set; }
        public string Evidence { get; set; }
        public bool IsDeduplicated { get; set; }
        public List<ChannelDeliveryResult> Deliveries { get; set; } = new List<ChannelDeliveryResult>();
        public DateTime DispatchedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public class AlertNotificationPreferences
    {
        public bool SoundEnabled { get; set; } = true;
        public bool BrowserNotification { get; set; } = true;
        public bool EmailEnabled { get; set; } = false;
        public string EmailAddress { get; set; }
        public bool TelegramEnabled { get; set; } = false;
        public string TelegramChatId { get; set; }
    }

    public class AlertNotificationDispatcherService
    {
        private static readonly Lazy<AlertNotificationDispatcherService> _instance =
            new Lazy<AlertNotificationDispatcherService>(() => new AlertNotificationDispatcherService());

        public static AlertNotificationDispatcherService Instance => _instance.Value;

        private readonly ConcurrentDictionary<string, DateTime> _dedupCache =
            new ConcurrentDictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private readonly HttpClient _httpClient;

        public AlertNotificationDispatcherService(HttpClient httpClient = null)
        {
            _httpClient = httpClient ?? new HttpClient();
        }

        public async Task<AlertDispatchResult> DispatchAlertAsync(
            string alertId,
            string symbol,
            decimal triggerPrice,
            string evidence,
            AlertNotificationPreferences preferences)
        {
            preferences = preferences ?? new AlertNotificationPreferences();

            var result = new AlertDispatchResult
            {
                AlertId = alertId,
                Symbol = symbol,
                TriggerPrice = triggerPrice,
                Evidence = evidence
            };

            // 1. Deduplication Check (60-second cooldown window per alert and minute bucket)
            long minuteEpoch = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60;
            string dedupKey = $"{alertId}|{minuteEpoch}|{Math.Round(triggerPrice, 2)}";

            if (_dedupCache.TryGetValue(dedupKey, out var lastFired) && (DateTime.UtcNow - lastFired).TotalSeconds < 60)
            {
                result.IsDeduplicated = true;
                result.Deliveries.Add(new ChannelDeliveryResult
                {
                    Channel = AlertChannel.InApp,
                    Status = DeliveryStatus.Deduplicated,
                    Details = "Alert trigger deduplicated: already fired within 60-second cooldown window."
                });
                return result;
            }

            _dedupCache[dedupKey] = DateTime.UtcNow;

            // Clean stale dedup cache entries (older than 10 minutes)
            if (_dedupCache.Count > 500)
            {
                var cutoff = DateTime.UtcNow.AddMinutes(-10);
                foreach (var kvp in _dedupCache)
                {
                    if (kvp.Value < cutoff) _dedupCache.TryRemove(kvp.Key, out _);
                }
            }

            // 2. Channel: In-App / Dashboard (Always active when alert triggers)
            result.Deliveries.Add(new ChannelDeliveryResult
            {
                Channel = AlertChannel.InApp,
                Status = DeliveryStatus.Delivered,
                Details = "In-App alert recorded in live dashboard event stream and database history."
            });

            // 3. Channel: Browser Notification
            if (preferences.BrowserNotification)
            {
                result.Deliveries.Add(new ChannelDeliveryResult
                {
                    Channel = AlertChannel.BrowserNotification,
                    Status = DeliveryStatus.Delivered,
                    Details = $"Web Notification payload prepared with SoundEnabled={preferences.SoundEnabled}."
                });
            }
            else
            {
                result.Deliveries.Add(new ChannelDeliveryResult
                {
                    Channel = AlertChannel.BrowserNotification,
                    Status = DeliveryStatus.SkippedDisabled,
                    Details = "Browser notifications disabled in user preferences."
                });
            }

            // 4. Channel: Email
            if (preferences.EmailEnabled && !string.IsNullOrWhiteSpace(preferences.EmailAddress))
            {
                var emailDelivery = await DispatchEmailWithRetryAsync(preferences.EmailAddress, symbol, triggerPrice, evidence);
                result.Deliveries.Add(emailDelivery);
            }
            else
            {
                result.Deliveries.Add(new ChannelDeliveryResult
                {
                    Channel = AlertChannel.Email,
                    Status = DeliveryStatus.SkippedDisabled,
                    Details = "Email channel disabled or email address unconfigured in user preferences."
                });
            }

            // 5. Channel: Telegram
            if (preferences.TelegramEnabled && !string.IsNullOrWhiteSpace(preferences.TelegramChatId))
            {
                var telegramDelivery = await DispatchTelegramWithRetryAsync(preferences.TelegramChatId, symbol, triggerPrice, evidence);
                result.Deliveries.Add(telegramDelivery);
            }
            else
            {
                result.Deliveries.Add(new ChannelDeliveryResult
                {
                    Channel = AlertChannel.Telegram,
                    Status = DeliveryStatus.SkippedDisabled,
                    Details = "Telegram channel disabled or Telegram chat ID unconfigured in user preferences."
                });
            }

            return result;
        }

        private async Task<ChannelDeliveryResult> DispatchEmailWithRetryAsync(string email, string symbol, decimal price, string evidence)
        {
            string host = ConfigurationManager.AppSettings["SmtpHost"];
            string user = ConfigurationManager.AppSettings["SmtpUser"];
            string pass = ConfigurationManager.AppSettings["SmtpPassword"];

            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user))
            {
                return new ChannelDeliveryResult
                {
                    Channel = AlertChannel.Email,
                    Status = DeliveryStatus.Unconfigured,
                    Details = "SMTP server not configured in application settings (SmtpHost/SmtpUser)."
                };
            }

            int attempts = 0;
            const int maxRetries = 2;
            string lastError = "";

            while (attempts <= maxRetries)
            {
                attempts++;
                try
                {
                    using (var client = new SmtpClient(host))
                    {
                        var mail = new MailMessage
                        {
                            From = new MailAddress(user, "MyTradeLab Alerts"),
                            Subject = $"[MyTradeLab Alert] {symbol} Triggered at {price}",
                            Body = $"Alert Triggered for {symbol}\nTrigger Price: {price}\nEvidence: {evidence}\nTimestamp: {DateTime.UtcNow:u}",
                            IsBodyHtml = false
                        };
                        mail.To.Add(email);
                        await client.SendMailAsync(mail).ConfigureAwait(false);

                        return new ChannelDeliveryResult
                        {
                            Channel = AlertChannel.Email,
                            Status = DeliveryStatus.Delivered,
                            Details = $"Email sent to {email} successfully.",
                            AttemptCount = attempts
                        };
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                    if (attempts <= maxRetries)
                    {
                        await Task.Delay(500 * attempts).ConfigureAwait(false);
                    }
                }
            }

            return new ChannelDeliveryResult
            {
                Channel = AlertChannel.Email,
                Status = DeliveryStatus.Failed,
                Details = $"Email delivery to {email} failed after {attempts} attempts: {lastError}",
                AttemptCount = attempts
            };
        }

        private async Task<ChannelDeliveryResult> DispatchTelegramWithRetryAsync(string chatId, string symbol, decimal price, string evidence)
        {
            string botToken = ConfigurationManager.AppSettings["TelegramBotToken"];
            if (string.IsNullOrWhiteSpace(botToken))
            {
                return new ChannelDeliveryResult
                {
                    Channel = AlertChannel.Telegram,
                    Status = DeliveryStatus.Unconfigured,
                    Details = "Telegram bot token not configured in application settings (TelegramBotToken)."
                };
            }

            int attempts = 0;
            const int maxRetries = 2;
            string lastError = "";

            string text = $"🔔 *MyTradeLab Alert Triggered*\n*Symbol:* `{symbol}`\n*Price:* `{price}`\n*Evidence:* {evidence}\n_Time:_ `{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC`";
            string url = $"https://api.telegram.org/bot{botToken}/sendMessage";

            while (attempts <= maxRetries)
            {
                attempts++;
                try
                {
                    var payload = new
                    {
                        chat_id = chatId,
                        text = text,
                        parse_mode = "Markdown"
                    };

                    var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
                    var response = await _httpClient.PostAsync(url, content).ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        return new ChannelDeliveryResult
                        {
                            Channel = AlertChannel.Telegram,
                            Status = DeliveryStatus.Delivered,
                            Details = $"Telegram alert delivered to chat {chatId}.",
                            AttemptCount = attempts
                        };
                    }
                    else
                    {
                        lastError = $"HTTP {(int)response.StatusCode}: {response.ReasonPhrase}";
                    }
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }

                if (attempts <= maxRetries)
                {
                    await Task.Delay(500 * attempts).ConfigureAwait(false);
                }
            }

            return new ChannelDeliveryResult
            {
                Channel = AlertChannel.Telegram,
                Status = DeliveryStatus.Failed,
                Details = $"Telegram delivery failed after {attempts} attempts: {lastError}",
                AttemptCount = attempts
            };
        }
    }
}
