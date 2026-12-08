using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Project;

namespace ProjectAPI.Services.DeltaExchange
{
    public static class DeltaExchangeBackgroundPoller
    {
        private static CancellationTokenSource _cts;
        private static Task _pollingTask;
        private static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(10); // Fast sync while live positions are open
        private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(25);   // Normal background sync when idle

        public static void Start()
        {
            if (_pollingTask != null && !_pollingTask.IsCompleted) return;
            _cts = new CancellationTokenSource();
            _pollingTask = Task.Run(() => PollLoopAsync(_cts.Token));
        }

        public static void Stop()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                _cts.Dispose();
                _cts = null;
            }
        }

        private static async Task PollLoopAsync(CancellationToken token)
        {
            // Initial delay on startup to let app and db initialize cleanly
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                return;
            }

            var syncService = new DeltaExchangeSyncService();

            while (!token.IsCancellationRequested)
            {
                try
                {
                    using (var db = new MyTradeLabContext())
                    {
                        var activeDeltaAccounts = db.DeltaExchangeAccounts
                            .Where(d => d.ConnectionStatus == "CONNECTED")
                            .Select(d => new { d.TradingAccountId, d.StaffLoginId })
                            .ToList();

                        foreach (var acc in activeDeltaAccounts)
                        {
                            if (token.IsCancellationRequested) break;
                            try
                            {
                                await syncService.SynchronizeAccountAsync(
                                    acc.StaffLoginId,
                                    acc.TradingAccountId,
                                    forceInitial: false,
                                    isSuperAdmin: true
                                ).ConfigureAwait(false);
                            }
                            catch
                            {
                                // Silent on background poll errors (e.g. rate limit, offline, or transient network)
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore transient db / polling errors
                }

                TimeSpan nextDelay = IdleInterval;
                try
                {
                    using (var db = new MyTradeLabContext())
                    {
                        if (db.DeltaExchangePositions.Any(p => p.Size != 0))
                        {
                            nextDelay = ActiveInterval;
                        }
                    }
                }
                catch { }

                try
                {
                    await Task.Delay(nextDelay, token).ConfigureAwait(false);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }
    }
}
