#!/usr/bin/env python3
"""
MyTradeLab — MetaTrader 5 Python Companion Daemon Bridge
Location: companions/mt5-bridge/mt5_daemon.py

Responsibilities:
1. IPC connection to locally running MetaTrader 5 terminal via official MetaTrader5 package.
2. Broker symbol normalization: strips suffixes (.r, .m, .raw, .pro, #, etc.) to canonical symbols (e.g. XAUUSD).
3. UTC normalization: normalizes timestamps to strict UTC ISO-8601 and Unix epoch seconds.
4. Sub-second streaming:
   - Formed candle & live tick rate every 300ms -> POST /api/market/tick
   - Account state & open positions every 500ms -> POST /api/trades/heartbeat
5. Closed deal reconciliation:
   - Polls history_deals_get every 5 seconds (filtering entry == 1, DEAL_ENTRY_OUT) -> POST /api/trades/sync-deals
6. Historical baseline loader:
   - Batch copy_rates_from_pos for baseline charting & backtesting -> POST /api/market/import-bars (SqlBulkCopy)
7. Strictly read-only market visualization. Follows the zero-live-execution guardrail.
"""

import sys
import os
import time
import argparse
import datetime
from datetime import timezone
import json
import logging
import requests

logging.basicConfig(
    level=logging.INFO,
    format="%(asctime)s [%(levelname)s] %(message)s",
    handlers=[logging.StreamHandler(sys.stdout)]
)
logger = logging.getLogger("MT5_Daemon")

# Attempt importing official MetaTrader5 package
try:
    import MetaTrader5 as mt5
    MT5_AVAILABLE = True
except ImportError:
    MT5_AVAILABLE = False
    logger.warning("MetaTrader5 python package not installed. Run: pip install MetaTrader5")

DEFAULT_API_URL = "http://localhost:44302"
TIMEFRAME_MAP = {
    "1M": "M1",
    "M1": "M1",
    "5M": "M5",
    "M5": "M5",
    "15M": "M15",
    "M15": "M15",
    "30M": "M30",
    "M30": "M30",
    "1H": "H1",
    "H1": "H1",
    "4H": "H4",
    "H4": "H4",
    "1D": "D1",
    "D1": "D1",
    "1W": "W1",
    "W1": "W1"
}

def clean_broker_suffix(raw_symbol: str) -> str:
    """
    Strips broker suffixes to resolve canonical symbol name.
    e.g. 'XAUUSD.r' -> 'XAUUSD', 'EURUSDm' -> 'EURUSD', 'BTCUSD.raw' -> 'BTCUSD', 'XAUUSD.pro' -> 'XAUUSD'
    """
    if not raw_symbol:
        return "XAUUSD"
    s = raw_symbol.strip().upper().replace("/", "")
    # Check for dots or hashes
    if "." in s:
        s = s.split(".")[0]
    if "#" in s:
        s = s.split("#")[0]
    # Check for trailing lowercase/uppercase suffixes
    for suffix in ["_SB", "_RAW", "RAW", "_ECN", "ECN", "_I", "_PRO", "PRO", "_M", "M", "_R", "R"]:
        if s.endswith(suffix) and len(s) > len(suffix) + 2:
            s = s[:-len(suffix)]
            break
    return s

def to_utc_iso(dt_or_timestamp) -> str:
    """Normalize timestamps to strict UTC ISO-8601 strings."""
    if isinstance(dt_or_timestamp, (int, float)):
        dt = datetime.datetime.fromtimestamp(dt_or_timestamp, tz=timezone.utc)
    elif isinstance(dt_or_timestamp, datetime.datetime):
        if dt_or_timestamp.tzinfo is None:
            dt = dt_or_timestamp.replace(tzinfo=timezone.utc)
        else:
            dt = dt_or_timestamp.astimezone(timezone.utc)
    else:
        dt = datetime.datetime.now(timezone.utc)
    return dt.strftime("%Y-%m-%dT%H:%M:%SZ")

def to_utc_epoch(dt_or_timestamp) -> int:
    """Normalize timestamps to Unix epoch seconds."""
    if isinstance(dt_or_timestamp, (int, float)):
        return int(dt_or_timestamp)
    elif isinstance(dt_or_timestamp, datetime.datetime):
        if dt_or_timestamp.tzinfo is None:
            dt_or_timestamp = dt_or_timestamp.replace(tzinfo=timezone.utc)
        return int(dt_or_timestamp.timestamp())
    return int(datetime.datetime.now(timezone.utc).timestamp())

def get_mt5_timeframe(tf_str: str):
    if not MT5_AVAILABLE:
        return 15
    tf = TIMEFRAME_MAP.get(tf_str.upper().strip(), "M15")
    mapping = {
        "M1": mt5.TIMEFRAME_M1,
        "M5": mt5.TIMEFRAME_M5,
        "M15": mt5.TIMEFRAME_M15,
        "M30": mt5.TIMEFRAME_M30,
        "H1": mt5.TIMEFRAME_H1,
        "H4": mt5.TIMEFRAME_H4,
        "D1": mt5.TIMEFRAME_D1,
        "W1": mt5.TIMEFRAME_W1,
    }
    return mapping.get(tf, mt5.TIMEFRAME_M15)

class Mt5CompanionDaemon:
    def __init__(self, api_base: str, symbol: str = "XAUUSD", timeframe: str = "M15"):
        self.api_base = api_base.rstrip("/")
        self.raw_symbol = symbol.strip()
        self.canonical_symbol = clean_broker_suffix(self.raw_symbol)
        self.timeframe = TIMEFRAME_MAP.get(timeframe.strip().upper(), "M15")
        self.session = requests.Session()
        self.session.headers.update({"Content-Type": "application/json"})
        self.initialized = False
        self.last_deal_sync_time = 0.0
        self.last_deal_from_dt = datetime.datetime.now(timezone.utc) - datetime.timedelta(days=90)
        self.account_login = 0
        self.broker_name = "MetaTrader 5"
        self.server_name = "MT5-Local"

    def connect(self) -> bool:
        if not MT5_AVAILABLE:
            logger.error("Cannot connect: MetaTrader5 package is missing. Install via: pip install MetaTrader5")
            return False

        logger.info("Connecting to MetaTrader 5 terminal IPC...")
        if not mt5.initialize():
            logger.error(f"mt5.initialize() failed, error code: {mt5.last_error()}")
            return False

        acc_info = mt5.account_info()
        if acc_info is not None:
            self.account_login = acc_info.login
            self.broker_name = acc_info.company or "FundedTraderMarkets"
            self.server_name = acc_info.server or "MT5-Server"
            logger.info(f"Connected to MT5 #{self.account_login} on {self.server_name} ({self.broker_name})")
            logger.info(f"Balance: ${acc_info.balance:,.2f} | Equity: ${acc_info.equity:,.2f} | Leverage: 1:{acc_info.leverage}")
        else:
            logger.warning("MT5 terminal connected, but no account currently logged in.")

        # Ensure symbol is selected in Market Watch
        if not mt5.symbol_select(self.raw_symbol, True):
            # Try canonical symbol
            if mt5.symbol_select(self.canonical_symbol, True):
                self.raw_symbol = self.canonical_symbol
            else:
                logger.warning(f"Could not select {self.raw_symbol} in Market Watch.")

        self.initialized = True
        return True

    def fetch_historical_bars(self, count: int = 500) -> bool:
        """Batch fetch historical OHLC bars using copy_rates_from_pos and ingest via SqlBulkCopy.
        Pulls historical bars up to the CURRENT forming candle (index 0 is current active bar)
        and normalizes all timestamps to strictly UTC UNIX seconds: Math.floor(date / 1000)."""
        if not self.initialized or not MT5_AVAILABLE:
            return False

        tf_enum = get_mt5_timeframe(self.timeframe)
        logger.info(f"Fetching historical baseline {count} bars for {self.raw_symbol} ({self.timeframe})...")
        # index 0 is the current active/forming bar
        rates = mt5.copy_rates_from_pos(self.raw_symbol, tf_enum, 0, count)

        if rates is None or len(rates) == 0:
            logger.warning(f"copy_rates_from_pos returned no data for {self.raw_symbol}.")
            return False

        tf_seconds = 900
        if self.timeframe in ("M1", "1M"): tf_seconds = 60
        elif self.timeframe in ("M5", "5M"): tf_seconds = 300
        elif self.timeframe in ("M15", "15M"): tf_seconds = 900
        elif self.timeframe in ("M30", "30M"): tf_seconds = 1800
        elif self.timeframe in ("H1", "1H"): tf_seconds = 3600
        elif self.timeframe in ("H4", "4H"): tf_seconds = 14400
        elif self.timeframe in ("D1", "1D"): tf_seconds = 86400

        now_sec = int(datetime.datetime.now(timezone.utc).timestamp())
        current_bucket = (now_sec // tf_seconds) * tf_seconds

        latest_mt5_time = int(rates[-1]['time']) if len(rates) > 0 else current_bucket
        if latest_mt5_time > 1e11:
            latest_mt5_time = latest_mt5_time // 1000

        # Calculate broker timezone offset relative to current UTC bucket
        offset = current_bucket - latest_mt5_time
        if abs(offset) < 86400:
            offset = int(round(offset / 1800.0) * 1800)
        else:
            offset = 0

        candles = []
        for r in rates:
            raw_t = int(r['time'])
            if raw_t > 1e11:
                raw_t = raw_t // 1000
            utc_t = raw_t + offset
            candles.append({
                "time": utc_t,
                "open": round(float(r['open']), 2),
                "high": round(float(r['high']), 2),
                "low": round(float(r['low']), 2),
                "close": round(float(r['close']), 2),
                "volume": float(r['tick_volume'])
            })

        candles.sort(key=lambda x: x["time"])

        payload = {
            "symbol": self.canonical_symbol,
            "timeframe": self.timeframe,
            "candles": candles
        }

        try:
            url = f"{self.api_base}/api/market/import-bars"
            resp = self.session.post(url, json=payload, timeout=8)
            if resp.status_code == 200:
                logger.info(f"Successfully bulk-imported {len(candles)} historical bars to {url}")
                return True
            else:
                logger.warning(f"Failed to bulk-import bars: HTTP {resp.status_code} - {resp.text}")
        except Exception as e:
            logger.error(f"Error posting batch candles: {e}")

        return False

    def stream_market_tick(self) -> None:
        """Poll symbol_info_tick and current forming bar every 300ms."""
        if not self.initialized or not MT5_AVAILABLE:
            return

        tick = mt5.symbol_info_tick(self.raw_symbol)
        if tick is None:
            return

        tf_enum = get_mt5_timeframe(self.timeframe)
        latest_bar = mt5.copy_rates_from_pos(self.raw_symbol, tf_enum, 0, 1)

        tf_seconds = 900
        if self.timeframe in ("M1", "1M"): tf_seconds = 60
        elif self.timeframe in ("M5", "5M"): tf_seconds = 300
        elif self.timeframe in ("M15", "15M"): tf_seconds = 900
        elif self.timeframe in ("M30", "30M"): tf_seconds = 1800
        elif self.timeframe in ("H1", "1H"): tf_seconds = 3600
        elif self.timeframe in ("H4", "4H"): tf_seconds = 14400
        elif self.timeframe in ("D1", "1D"): tf_seconds = 86400

        now_utc = int(datetime.datetime.now(timezone.utc).timestamp())
        current_candle_time = (now_utc // tf_seconds) * tf_seconds

        bar_open = float(tick.bid)
        bar_high = float(tick.ask)
        bar_low = float(tick.bid)
        bar_close = float(tick.bid)
        bar_vol = 1.0
        bar_time = current_candle_time

        if latest_bar is not None and len(latest_bar) > 0:
            b = latest_bar[0]
            bar_open = round(float(b['open']), 2)
            bar_high = round(max(float(b['high']), float(tick.ask)), 2)
            bar_low = round(min(float(b['low']), float(tick.bid)), 2)
            bar_close = round(float(tick.bid), 2)
            bar_vol = float(b['tick_volume'])

        payload = {
            "symbol": self.canonical_symbol,
            "time": bar_time,
            "open": bar_open,
            "high": bar_high,
            "low": bar_low,
            "close": bar_close,
            "volume": bar_vol,
            "bid": round(float(tick.bid), 2),
            "ask": round(float(tick.ask), 2)
        }

        try:
            url = f"{self.api_base}/api/market/tick"
            self.session.post(url, json=payload, timeout=1.5)
        except Exception:
            pass

    def stream_account_heartbeat(self) -> None:
        """Stream sub-second account state and open positions every 500ms."""
        if not self.initialized or not MT5_AVAILABLE:
            return

        acc = mt5.account_info()
        if acc is None:
            return

        self.account_login = acc.login
        positions = mt5.positions_get()
        pos_list = []

        if positions is not None:
            for p in positions:
                p_type = "BUY" if p.type == 0 else "SELL"
                pos_list.append({
                    "ticket": int(p.ticket),
                    "symbol": clean_broker_suffix(p.symbol),
                    "type": p_type,
                    "volume": float(p.volume),
                    "open_price": round(float(p.price_open), 5),
                    "current_price": round(float(p.price_current), 5),
                    "sl": round(float(p.sl), 5) if p.sl > 0 else None,
                    "tp": round(float(p.tp), 5) if p.tp > 0 else None,
                    "profit": round(float(p.profit), 2),
                    "comment": p.comment or ""
                })

        floating_profit = round(float(acc.equity - acc.balance), 2)
        margin_level = round(float(acc.margin_level), 2) if acc.margin > 0 else 0.0

        payload = {
            "login": int(acc.login),
            "broker": acc.company or self.broker_name,
            "server": acc.server or self.server_name,
            "balance": round(float(acc.balance), 2),
            "equity": round(float(acc.equity), 2),
            "margin": round(float(acc.margin), 2),
            "free_margin": round(float(acc.margin_free), 2),
            "floating_profit": floating_profit,
            "margin_level": margin_level,
            "currency": acc.currency or "USD",
            "timestamp": to_utc_iso(datetime.datetime.now(timezone.utc)),
            "positions": pos_list
        }

        try:
            url = f"{self.api_base}/api/trades/heartbeat"
            self.session.post(url, json=payload, timeout=1.5)
        except Exception:
            pass

    def sync_closed_deals(self) -> None:
        """Poll closed deals every 5s, filtering for closing executions (entry == 1, DEAL_ENTRY_OUT)."""
        if not self.initialized or not MT5_AVAILABLE:
            return

        now = time.time()
        if now - self.last_deal_sync_time < 5.0:
            return

        self.last_deal_sync_time = now
        to_dt = datetime.datetime.now(timezone.utc) + datetime.timedelta(days=1)
        deals = mt5.history_deals_get(self.last_deal_from_dt, to_dt)

        if deals is None or len(deals) == 0:
            return

        closing_deals = []
        for d in deals:
            # entry == 1 indicates closing execution (DEAL_ENTRY_OUT or DEAL_ENTRY_INOUT)
            if getattr(d, 'entry', 0) in (1, 2):
                dir_str = "BUY" if d.type == 0 else ("SELL" if d.type == 1 else "OTHER")
                open_price = float(getattr(d, 'price_open', d.price))

                closing_deals.append({
                    "ticketId": int(d.ticket),
                    "orderId": int(d.order),
                    "symbol": clean_broker_suffix(d.symbol),
                    "direction": dir_str,
                    "lotSize": float(d.volume),
                    "openPrice": round(open_price, 5),
                    "closePrice": round(float(d.price), 5),
                    "openTime": to_utc_iso(d.time - 900),
                    "closeTime": to_utc_iso(d.time),
                    "profit": round(float(d.profit), 2),
                    "commission": round(float(d.commission), 2),
                    "swap": round(float(d.swap), 2),
                    "netProfit": round(float(d.profit + d.commission + d.swap), 2),
                    "comment": d.comment or ""
                })

        if len(closing_deals) > 0:
            payload = {
                "login": self.account_login,
                "deals": closing_deals
            }
            try:
                url = f"{self.api_base}/api/trades/sync-deals"
                resp = self.session.post(url, json=payload, timeout=5)
                if resp.status_code == 200:
                    data = resp.json()
                    new_ingested = data.get("NewTradesIngested", 0)
                    if new_ingested > 0:
                        logger.info(f"Ingested {new_ingested} newly closed broker deals into MyTradeLab.")
            except Exception as e:
                logger.error(f"Error syncing closed deals: {e}")

    def discover_symbols(self, post_to_api: bool = True) -> list:
        """
        Dynamically discover available broker symbols using mt5.symbols_get() and mt5.symbol_info().
        Collects specifications:
        - Symbol name (raw and canonical)
        - Digits
        - Point and tick size
        - Tick value
        - Contract size
        - Trading status (trade_mode)
        - Spread
        - Volume constraints (volume_min, volume_max, volume_step)
        - Supported timeframes
        - Historical data availability (probed via copy_rates_from_pos)
        """
        if not self.initialized or not MT5_AVAILABLE:
            logger.warning("MT5 not initialized. Cannot discover symbols.")
            return []

        logger.info("Starting dynamic MT5 symbol discovery via mt5.symbols_get()...")
        symbols = mt5.symbols_get()
        if symbols is None:
            logger.warning(f"mt5.symbols_get() returned None. Error: {mt5.last_error()}")
            return []

        discovered = []
        logger.info(f"Discovered {len(symbols)} total broker symbols. Inspecting specifications...")

        for sym in symbols:
            try:
                raw_name = sym.name
                canonical_name = clean_broker_suffix(raw_name)

                # Collect specifications safely
                digits = getattr(sym, 'digits', 2)
                point = float(getattr(sym, 'point', 0.01))
                tick_size = float(getattr(sym, 'trade_tick_size', point))
                tick_value = float(getattr(sym, 'trade_tick_value', 0.0))
                contract_size = float(getattr(sym, 'trade_contract_size', 1.0))
                spread = float(getattr(sym, 'spread', 0.0))
                trade_mode = int(getattr(sym, 'trade_mode', 4))
                is_trade_enabled = trade_mode != 0  # 0 = disabled

                volume_min = float(getattr(sym, 'volume_min', 0.01))
                volume_max = float(getattr(sym, 'volume_max', 100.0))
                volume_step = float(getattr(sym, 'volume_step', 0.01))

                # Check historical data availability probe (test 5 bars on M15)
                has_history = False
                bar_count = 0
                first_bar_utc = None
                last_bar_utc = None

                # Only probe historical bars for selected or visible symbols to keep discovery fast
                if is_trade_enabled and (getattr(sym, 'visible', False) or getattr(sym, 'select', False)):
                    rates = mt5.copy_rates_from_pos(raw_name, mt5.TIMEFRAME_M15, 0, 5)
                    if rates is not None and len(rates) > 0:
                        has_history = True
                        bar_count = len(rates)
                        first_bar_utc = int(rates[0]['time'])
                        last_bar_utc = int(rates[-1]['time'])

                spec = {
                    "symbol": canonical_name,
                    "rawSymbol": raw_name,
                    "digits": digits,
                    "pointSize": point,
                    "tickSize": tick_size,
                    "tickValue": tick_value if tick_value > 0 else None,
                    "contractSize": contract_size,
                    "spread": spread if spread > 0 else None,
                    "isTradeEnabled": is_trade_enabled,
                    "tradeMode": trade_mode,
                    "volumeMin": volume_min,
                    "volumeMax": volume_max,
                    "volumeStep": volume_step,
                    "supportedTimeframes": ["M1", "M5", "M15", "M30", "H1", "H4", "D1", "W1"],
                    "hasVerifiedHistoricalBars": has_history,
                    "verifiedBarCount": bar_count,
                    "firstBarUtc": first_bar_utc,
                    "lastBarUtc": last_bar_utc,
                    "provenance": 1 # BrokerHistorical
                }
                discovered.append(spec)
            except Exception as e:
                logger.debug(f"Error parsing symbol {getattr(sym, 'name', 'unknown')}: {e}")
                continue

        logger.info(f"Successfully processed {len(discovered)} symbol specifications.")

        if post_to_api and len(discovered) > 0:
            try:
                url = f"{self.api_base}/api/market/symbol-registry"
                resp = self.session.post(url, json=discovered, timeout=10)
                if resp.status_code == 200:
                    logger.info(f"Registered {len(discovered)} symbol specifications with MyTradeLab backend at {url}.")
                else:
                    logger.warning(f"Failed to post symbol registry to {url}: HTTP {resp.status_code} - {resp.text}")
            except Exception as e:
                logger.error(f"Error posting symbol registry to backend: {e}")

        return discovered

    def run(self) -> None:
        """Main loop: sub-second streaming engine."""
        if not self.connect():
            logger.error("Initialization failed. Terminating MT5 Companion Daemon.")
            return

        # 1. Dynamic Broker Symbol Discovery: Discover specifications and register with backend
        try:
            self.discover_symbols(post_to_api=True)
        except Exception as e:
            logger.warning(f"Initial symbol discovery warning: {e}")

        # 2. Pre-load historical baseline bars into SQL Server
        self.fetch_historical_bars(count=500)

        logger.info(f"Sub-second streaming loop started for {self.canonical_symbol} ({self.timeframe})...")
        logger.info("  -> /api/market/tick every 300ms")
        logger.info("  -> /api/trades/heartbeat every 500ms")
        logger.info("  -> /api/trades/sync-deals every 5s")

        last_heartbeat = 0.0

        try:
            while True:
                now = time.time()

                # Stream live forming tick every 300ms
                self.stream_market_tick()

                # Stream account heartbeat every 500ms
                if now - last_heartbeat >= 0.5:
                    self.stream_account_heartbeat()
                    last_heartbeat = now

                # Sync closed deals every 5 seconds
                self.sync_closed_deals()

                time.sleep(0.3)
        except KeyboardInterrupt:
            logger.info("MT5 Companion Daemon interrupted by user. Shutting down cleanly.")
        finally:
            if MT5_AVAILABLE:
                mt5.shutdown()
            logger.info("MT5 connection terminated.")

def main():
    parser = argparse.ArgumentParser(description="MyTradeLab MetaTrader 5 Companion Daemon Bridge")
    parser.add_argument("--api-url", default=DEFAULT_API_URL, help="Base URL of ASP.NET Web API (e.g. http://localhost:44302 or http://localhost:60775)")
    parser.add_argument("--symbol", default="XAUUSD", help="Target broker symbol (e.g. XAUUSD, XAUUSD.r, EURUSD)")
    parser.add_argument("--timeframe", default="M15", help="Timeframe (e.g. 1m, 5m, 15m, 1h, 4h, 1D)")
    parser.add_argument("--discover-symbols", action="store_true", help="Run one-shot broker symbol discovery and export specifications")
    args = parser.parse_args()

    daemon = Mt5CompanionDaemon(api_base=args.api_url, symbol=args.symbol, timeframe=args.timeframe)
    if args.discover_symbols:
        if daemon.connect():
            specs = daemon.discover_symbols(post_to_api=True)
            print(json.dumps(specs, indent=2))
            if MT5_AVAILABLE:
                mt5.shutdown()
        return

    daemon.run()

if __name__ == "__main__":
    main()
