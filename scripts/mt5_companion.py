#!/usr/bin/env python3
"""
MyTradeLab — MetaTrader 5 Python Companion Bridge
Streams real-time market data from MetaTrader 5 terminal over WebSocket.
Endpoint: ws://127.0.0.1:8001/ws/stream

Requirements:
  pip install MetaTrader5 websockets

Usage:
  python scripts/mt5_companion.py
  python scripts/mt5_companion.py --port 8001
"""

import sys
import json
import asyncio
import argparse
from datetime import datetime

try:
    import websockets
except ImportError:
    print("[ERROR] 'websockets' package is not installed. Run: pip install websockets")
    sys.exit(1)

try:
    import MetaTrader5 as mt5
    MT5_AVAILABLE = True
except ImportError:
    MT5_AVAILABLE = False
    print("[WARNING] 'MetaTrader5' package not installed. Real MT5 IPC unavailable.")

# Symbol normalization map
SYMBOL_MAP = {
    'XAUUSD': ['XAUUSD', 'XAUUSDm', 'GOLD', 'XAUUSD.a', 'XAUUSD.raw', 'XAUUSD.pro', 'XAU/USD'],
    'EURUSD': ['EURUSD', 'EURUSDm', 'EURUSD.a', 'EUR/USD'],
    'GBPUSD': ['GBPUSD', 'GBPUSDm', 'GBPUSD.a', 'GBP/USD']
}

def resolve_broker_symbol(symbol: str) -> str:
    clean = symbol.replace('/', '').upper()
    if not MT5_AVAILABLE:
        return clean

    # First try exact symbol
    info = mt5.symbol_info(clean)
    if info is not None:
        return clean

    # Try aliases
    for canonical, aliases in SYMBOL_MAP.items():
        if clean == canonical or clean in aliases:
            for alias in aliases:
                info = mt5.symbol_info(alias)
                if info is not None:
                    return alias

    return clean

class MT5CompanionServer:
    def __init__(self, host: str = "127.0.0.1", port: int = 8001):
        self.host = host
        self.port = port
        self.subscriptions = {} # websocket -> set(symbols)
        self.mt5_initialized = False

    def init_mt5(self) -> bool:
        if not MT5_AVAILABLE:
            return False
        if not mt5.initialize():
            print(f"[MT5 Companion] mt5.initialize() failed, error code: {mt5.last_error()}")
            return False
        self.mt5_initialized = True
        terminal_info = mt5.terminal_info()
        print(f"[MT5 Companion] Connected to MT5 Terminal build {terminal_info.build if terminal_info else 'unknown'}")
        return True

    async def handle_connection(self, websocket):
        client_id = f"{websocket.remote_address[0]}:{websocket.remote_address[1]}"
        print(f"[MT5 Companion] Client connected from {client_id}")
        self.subscriptions[websocket] = set()

        # Send greeting
        await websocket.send(json.dumps({
            "type": "connected",
            "message": "Connected to MyTradeLab MT5 Python Companion",
            "endpoint": f"ws://{self.host}:{self.port}/ws/stream"
        }))

        try:
            async for raw in websocket:
                try:
                    data = json.loads(raw)
                    cmd = data.get("command") or data.get("action")
                    if cmd == "subscribe":
                        requested = data.get("symbol", "XAUUSD")
                        tf = data.get("timeframe", "M1")
                        broker_sym = resolve_broker_symbol(requested)

                        if MT5_AVAILABLE and self.mt5_initialized:
                            mt5.symbol_select(broker_sym, True)

                        self.subscriptions[websocket].add(broker_sym)
                        print(f"[MT5 Companion] Client subscribed to {broker_sym} (requested: {requested})")

                        await websocket.send(json.dumps({
                            "type": "subscribed",
                            "symbol": requested,
                            "broker_symbol": broker_sym,
                            "timeframe": tf
                        }))

                    elif cmd == "unsubscribe":
                        requested = data.get("symbol", "XAUUSD")
                        broker_sym = resolve_broker_symbol(requested)
                        self.subscriptions[websocket].discard(broker_sym)
                        print(f"[MT5 Companion] Client unsubscribed from {broker_sym}")

                        await websocket.send(json.dumps({
                            "type": "unsubscribed",
                            "symbol": requested
                        }))

                    elif data.get("type") == "ping":
                        await websocket.send(json.dumps({"type": "pong"}))

                except json.JSONDecodeError:
                    await websocket.send(json.dumps({"type": "error", "message": "Invalid JSON"}))

        except websockets.exceptions.ConnectionClosed:
            pass
        finally:
            print(f"[MT5 Companion] Client disconnected: {client_id}")
            self.subscriptions.pop(websocket, None)

    async def broadcast_ticks(self):
        while True:
            await asyncio.sleep(0.5)
            if not self.subscriptions:
                continue

            active_symbols = set()
            for subs in self.subscriptions.values():
                active_symbols.update(subs)

            for sym in active_symbols:
                tick_data = None
                if MT5_AVAILABLE and self.mt5_initialized:
                    tick = mt5.symbol_info_tick(sym)
                    if tick:
                        mid = (tick.bid + tick.ask) / 2.0
                        tick_data = {
                            "type": "tick",
                            "symbol": sym,
                            "time": int(tick.time),
                            "bid": round(tick.bid, 2),
                            "ask": round(tick.ask, 2),
                            "price": round(tick.last if tick.last > 0 else mid, 2),
                            "volume": int(tick.volume) if tick.volume > 0 else 1
                        }

                if tick_data:
                    payload = json.dumps(tick_data)
                    dead = []
                    for ws, subs in self.subscriptions.items():
                        if sym in subs:
                            try:
                                await ws.send(payload)
                            except:
                                dead.append(ws)
                    for d in dead:
                        self.subscriptions.pop(d, None)

    async def run(self):
        self.init_mt5()
        server = await websockets.serve(self.handle_connection, self.host, self.port)
        print(f"[MT5 Companion] Server listening on ws://{self.host}:{self.port}/ws/stream")
        await asyncio.gather(server.wait_closed(), self.broadcast_ticks())

def main():
    parser = argparse.ArgumentParser(description="MyTradeLab MT5 Local Companion Bridge")
    parser.add_argument("--host", default="127.0.0.1", help="Host to listen on")
    parser.add_argument("--port", type=int, default=8001, help="Port to listen on")
    args = parser.parse_args()

    bridge = MT5CompanionServer(host=args.host, port=args.port)
    try:
        asyncio.run(bridge.run())
    except KeyboardInterrupt:
        print("\n[MT5 Companion] Shutting down.")
        if MT5_AVAILABLE and bridge.mt5_initialized:
            mt5.shutdown()

if __name__ == "__main__":
    main()
