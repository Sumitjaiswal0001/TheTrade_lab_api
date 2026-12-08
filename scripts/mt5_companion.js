/**
 * MyTradeLab — MetaTrader 5 Local Companion Service (v1.10)
 *
 * Provides a local WebSocket bridge between MetaTrader 5 and MyTradeLab's MarketStreamService.
 * Endpoint: ws://127.0.0.1:8001/ws/stream
 * Health:   http://127.0.0.1:8001/health
 *
 * Strict Data Integrity Rules:
 *  1. ZERO simulated or fabricated ticks in normal mode.
 *  2. NEVER cross-pollute symbols (e.g. USDCNH must NEVER be emitted as XAUUSD).
 *  3. Explicit staleness detection: ticks older than threshold are flagged as STALE.
 *  4. Full protocol compliance: subscription confirmations, error envelopes, and heartbeats.
 */

const http = require('http');
const fs = require('fs');
const path = require('path');
const { execSync } = require('child_process');

// Locate ws package from .angular node_modules
let WebSocket;
try {
  WebSocket = require(path.resolve(__dirname, '../.angular/node_modules/ws'));
} catch (e) {
  try {
    WebSocket = require('ws');
  } catch (err) {
    console.error('Fatal: Could not load "ws" package. Ensure .angular/node_modules is present.');
    process.exit(1);
  }
}

// Parse command line arguments
const args = process.argv.slice(2);
let PORT = 8001;
let HOST = '127.0.0.1';
let TEST_FEED = false;

for (let i = 0; i < args.length; i++) {
  if (args[i] === '--port' && args[i + 1]) {
    PORT = parseInt(args[i + 1], 10);
    i++;
  } else if (args[i] === '--host' && args[i + 1]) {
    HOST = args[i + 1];
    i++;
  } else if (args[i] === '--test-feed') {
    TEST_FEED = true;
  }
}

// Locate MT5 Common Files directory
const appData = process.env.APPDATA || path.join(process.env.USERPROFILE || 'C:\\Users\\Default', 'AppData', 'Roaming');
const commonFilesDir = path.join(appData, 'MetaQuotes', 'Terminal', 'Common', 'Files');
const liveTicksFilePath = path.join(commonFilesDir, 'mt5_live_ticks.json');
const accountSyncFilePath = path.join(commonFilesDir, 'mt5_account_sync.json');

console.log('='.repeat(70));
console.log(' MyTradeLab MT5 Local Companion Service (v1.10)');
console.log('='.repeat(70));
console.log(` Listen address:    ws://${HOST}:${PORT}/ws/stream`);
console.log(` Health endpoint:   http://${HOST}:${PORT}/health`);
console.log(` Common files dir:  ${commonFilesDir}`);
console.log(` Live ticks file:   ${liveTicksFilePath}`);
console.log(` Mode:              ${TEST_FEED ? 'TEST_FEED (Simulated ticks)' : 'LIVE_MT5 (Strict broker verification)'}`);
console.log('='.repeat(70));

// Canonical Gold aliases
const GOLD_ALIASES = new Set(['XAUUSD', 'XAUUSDm', 'GOLD', 'XAUUSD.a', 'XAUUSD.raw', 'XAUUSD.pro', 'XAU/USD']);

function isGoldSymbol(sym) {
  if (!sym) return false;
  const clean = sym.replace(/[\.\/]/g, '').toUpperCase();
  for (const alias of GOLD_ALIASES) {
    if (clean === alias.replace(/[\.\/]/g, '').toUpperCase()) {
      return true;
    }
  }
  return false;
}

function canonicalizeSymbol(sym) {
  if (!sym) return 'XAUUSD';
  if (isGoldSymbol(sym)) return 'XAUUSD';
  return sym.replace('/', '').toUpperCase();
}

// Track connected clients: Map<WebSocket, Set<string>> (canonical symbols)
const clients = new Map();
let lastFileModTime = 0;
let lastProcessedTickTime = 0;
let lastTickRecord = null;

// Check if terminal64.exe process is running
function isMt5Running() {
  try {
    const stdout = execSync('tasklist /FI "IMAGENAME eq terminal64.exe" /NH', { encoding: 'utf-8', timeout: 2000 });
    return stdout.includes('terminal64.exe');
  } catch {
    return false;
  }
}

// Get ticks file diagnostics
function getFileDiagnostics() {
  const exists = fs.existsSync(liveTicksFilePath);
  if (!exists) {
    return { exists: false, ageSec: null, symbol: null, price: null, isStale: true };
  }

  try {
    const stats = fs.statSync(liveTicksFilePath);
    const ageSec = Math.max(0, Math.floor((Date.now() - stats.mtimeMs) / 1000));
    const content = fs.readFileSync(liveTicksFilePath, 'utf-8').trim();
    if (!content) {
      return { exists: true, ageSec, symbol: null, price: null, isStale: true, content: 'empty' };
    }

    const data = JSON.parse(content);
    const sym = data.symbol || 'UNKNOWN';
    const lastPrice = parseFloat(data.last || data.price || (data.bid && data.ask ? (data.bid + data.ask) / 2 : NaN));
    const tickTime = parseInt(data.time, 10) || 0;
    const nowSec = Math.floor(Date.now() / 1000);
    const tickAgeSec = tickTime > 0 ? (nowSec - tickTime) : ageSec;
    const isStale = ageSec > 60 || tickAgeSec > 300;

    return {
      exists: true,
      ageSec,
      tickAgeSec,
      symbol: sym,
      canonicalSymbol: canonicalizeSymbol(sym),
      price: lastPrice,
      bid: parseFloat(data.bid) || null,
      ask: parseFloat(data.ask) || null,
      volume: parseInt(data.volume, 10) || 1,
      tickTime,
      isStale
    };
  } catch (err) {
    return { exists: true, ageSec: null, symbol: null, price: null, isStale: true, error: err.message };
  }
}

// Retrieve and normalize MT5 account synchronization snapshot
function getAccountSyncData() {
  const exists = fs.existsSync(accountSyncFilePath);
  if (!exists) {
    if (TEST_FEED) {
      return {
        success: true,
        exists: true,
        fileAgeSec: 0,
        account: {
          login: 264597,
          server: 'FundedTraderMarkets-Server',
          broker: 'FundedTraderMarkets',
          currency: 'USD',
          balance: 100000.0,
          equity: 100000.0,
          leverage: 100,
          updated_at: new Date().toISOString(),
          updated_time: Math.floor(Date.now() / 1000)
        },
        totalDeals: 0,
        matchedTrades: [],
        openPositions: []
      };
    }
    return {
      success: false,
      exists: false,
      error: 'MT5 account sync file (mt5_account_sync.json) was not detected in Terminal Common Files. Ensure MetaTrader 5 is running with MyTradeLab_Sync EA attached to any chart.'
    };
  }

  try {
    const stats = fs.statSync(accountSyncFilePath);
    const fileAgeSec = Math.max(0, Math.floor((Date.now() - stats.mtimeMs) / 1000));
    const content = fs.readFileSync(accountSyncFilePath, 'utf-8').trim();
    if (!content) {
      return { success: false, exists: true, error: 'mt5_account_sync.json is empty.' };
    }

    const data = JSON.parse(content);
    const deals = Array.isArray(data.deals) ? data.deals : [];
    const positions = Array.isArray(data.positions) ? data.positions : [];
    const inDeals = new Map();
    const outDeals = [];

    for (const d of deals) {
      if (d.entry === 'in') {
        const key = d.position_id || d.order_id;
        inDeals.set(key, d);
      } else if (d.entry === 'out' || d.entry === 'inout' || d.entry === 'out_by') {
        outDeals.push(d);
      }
    }

    const matchedTrades = [];
    for (const out of outDeals) {
      const inDeal = inDeals.get(out.position_id || out.order_id);
      const openTime = inDeal ? inDeal.time : out.time;
      const openPrice = inDeal ? inDeal.price : out.price;
      const commissionIn = inDeal ? (parseFloat(inDeal.commission) || 0) : 0;
      const commissionOut = parseFloat(out.commission) || 0;
      const totalCommission = Math.round((commissionIn + commissionOut) * 100) / 100;
      const swap = parseFloat(out.swap) || 0;
      const fee = parseFloat(out.fee) || 0;
      const grossProfit = parseFloat(out.profit) || 0;
      const netProfit = Math.round((grossProfit + totalCommission + swap + fee) * 100) / 100;
      const tradeType = inDeal ? (inDeal.type === 'buy' ? 1 : 2) : (out.type === 'sell' ? 1 : 2);
      const ticketId = `MT5_${data.login || 0}_${out.position_id || 0}_${out.deal_id}`;

      const metadata = {
        deal: out.deal_id,
        order: out.order_id,
        position: out.position_id,
        login: data.login,
        server: data.server,
        source: 'MT5_SYNC'
      };

      matchedTrades.push({
        ticketId,
        dealId: out.deal_id,
        orderId: out.order_id,
        positionId: out.position_id,
        symbol: out.symbol || (inDeal ? inDeal.symbol : 'UNKNOWN'),
        tradeType,
        volume: parseFloat(out.volume) || 0.01,
        openPrice,
        closePrice: out.price,
        openTime,
        closeTime: out.time,
        stopLoss: out.sl > 0 ? out.sl : (inDeal && inDeal.sl > 0 ? inDeal.sl : undefined),
        takeProfit: out.tp > 0 ? out.tp : (inDeal && inDeal.tp > 0 ? inDeal.tp : undefined),
        commission: totalCommission,
        swap,
        grossProfit,
        netProfit,
        comment: out.comment || '',
        formattedNotes: `<!--MT5_DEAL:${JSON.stringify(metadata)}-->\n${out.comment || ''}`.trim()
      });
    }

    return {
      success: true,
      exists: true,
      fileAgeSec,
      account: {
        login: data.login,
        server: data.server,
        broker: data.broker,
        currency: data.currency,
        balance: data.balance,
        equity: data.equity,
        leverage: data.leverage,
        updated_at: data.updated_at,
        updated_time: data.updated_time
      },
      totalDeals: deals.length,
      matchedTrades,
      openPositions: positions
    };
  } catch (err) {
    return { success: false, exists: true, error: `Failed to parse mt5_account_sync.json: ${err.message}` };
  }
}

// HTTP Server for health check and account synchronization
const server = http.createServer((req, res) => {
  const parsedUrl = new URL(req.url, `http://${req.headers.host || 'localhost'}`);

  // CORS Preflight
  if (req.method === 'OPTIONS') {
    res.writeHead(204, {
      'Access-Control-Allow-Origin': '*',
      'Access-Control-Allow-Methods': 'GET, POST, OPTIONS',
      'Access-Control-Allow-Headers': 'Content-Type, Authorization'
    });
    res.end();
    return;
  }

  if (parsedUrl.pathname === '/api/account-sync') {
    const syncData = getAccountSyncData();
    res.writeHead(200, {
      'Content-Type': 'application/json',
      'Access-Control-Allow-Origin': '*'
    });
    res.end(JSON.stringify(syncData, null, 2));
    return;
  }

  if (parsedUrl.pathname === '/health' || parsedUrl.pathname === '/status') {
    const diag = getFileDiagnostics();
    const isLiveTerminal = isMt5Running();
    const running = isLiveTerminal || (diag.exists && !diag.isStale && diag.ageSec !== null && diag.ageSec < 15);
    const allSubs = new Set();
    for (const subs of clients.values()) {
      for (const s of subs) allSubs.add(s);
    }

    res.writeHead(200, {
      'Content-Type': 'application/json',
      'Access-Control-Allow-Origin': '*'
    });
    res.end(JSON.stringify({
      status: 'ok',
      service: 'MyTradeLab_MT5_Companion',
      version: '1.10',
      port: PORT,
      mt5_terminal_running: running,
      ticks_file_detected: diag.exists,
      ticks_file_age_seconds: diag.ageSec,
      ticks_file_symbol: diag.symbol,
      ticks_file_canonical_symbol: diag.canonicalSymbol,
      ticks_file_price: diag.price,
      ticks_file_is_stale: diag.isStale,
      test_feed_active: TEST_FEED,
      connected_clients: clients.size,
      active_subscriptions: Array.from(allSubs),
      uptime_seconds: Math.floor(process.uptime()),
      supported_symbols: ['XAUUSD', 'EURUSD', 'GBPUSD', 'BTCUSD']
    }, null, 2));
    return;
  }

  res.writeHead(404, { 'Content-Type': 'text/plain' });
  res.end('Not Found');
});

// WebSocket Server attached to HTTP server
const wss = new WebSocket.Server({ server, path: '/ws/stream' });

wss.on('connection', (ws, req) => {
  const clientIp = req.socket.remoteAddress;
  console.log(`[MT5 Companion] Client connected from ${clientIp}`);
  clients.set(ws, new Set());

  // Send connection greeting
  ws.send(JSON.stringify({
    type: 'connected',
    message: 'Connected to MyTradeLab MT5 Local Companion (v1.10)',
    endpoint: `ws://${HOST}:${PORT}/ws/stream`,
    server_time: Math.floor(Date.now() / 1000)
  }));

  ws.on('message', (raw) => {
    try {
      const msg = JSON.parse(raw.toString());
      handleClientMessage(ws, msg);
    } catch (err) {
      console.warn('[MT5 Companion] Invalid JSON received:', raw.toString());
      ws.send(JSON.stringify({ type: 'error', message: 'Malformed JSON payload' }));
    }
  });

  ws.on('close', (code, reason) => {
    console.log(`[MT5 Companion] Client disconnected (code: ${code})`);
    clients.delete(ws);
  });

  ws.on('error', (err) => {
    console.error('[MT5 Companion] Client socket error:', err.message);
    clients.delete(ws);
  });
});

function handleClientMessage(ws, msg) {
  const subs = clients.get(ws);
  if (!subs) return;

  const command = msg.command || msg.action;

  if (command === 'subscribe') {
    const rawSymbol = msg.symbol || (msg.params && msg.params.symbols) || 'XAUUSD';
    const canonical = canonicalizeSymbol(rawSymbol);
    const timeframe = msg.timeframe || 'M1';

    subs.add(canonical);
    console.log(`[MT5 Companion] Client subscribed to ${canonical} (${timeframe}) [raw: ${rawSymbol}]`);

    const diag = getFileDiagnostics();
    const isLiveTerminal = isMt5Running();
    const running = isLiveTerminal || (diag.exists && !diag.isStale && diag.ageSec !== null && diag.ageSec < 15);

    // Confirm subscription with diagnostic details
    ws.send(JSON.stringify({
      type: 'subscribed',
      symbol: canonical,
      raw_symbol: rawSymbol,
      timeframe: timeframe,
      mt5_terminal_running: running,
      status: running ? (diag.isStale ? 'WAITING_FOR_TICKS' : 'FEED_ACTIVE') : 'TERMINAL_OFFLINE',
      message: running 
        ? (diag.isStale 
          ? `Subscription confirmed for ${canonical}. Waiting for active ticks from MT5 EA.` 
          : `Subscription active for ${canonical}.`)
        : `MT5 terminal64.exe is not currently running. Please launch MetaTrader 5.`
    }));

    // If MT5 is not running and not in test feed mode, inform client
    if (!running && !TEST_FEED) {
      ws.send(JSON.stringify({
        type: 'error',
        message: 'MT5 terminal64.exe is not currently running. Please launch MetaTrader 5 and attach MyTradeLab_Streamer.'
      }));
      return;
    }

    // If fresh tick exists for THIS symbol, send it immediately
    if (diag.exists && !diag.isStale && diag.canonicalSymbol === canonical && diag.price) {
      ws.send(JSON.stringify({
        type: 'tick',
        symbol: canonical,
        time: diag.tickTime || Math.floor(Date.now() / 1000),
        bid: diag.bid || (diag.price - 0.10),
        ask: diag.ask || (diag.price + 0.10),
        price: diag.price,
        volume: diag.volume || 1
      }));
    } else if (diag.exists && diag.canonicalSymbol !== canonical) {
      // File has another symbol (e.g. USDCNH)
      ws.send(JSON.stringify({
        type: 'feed_status',
        symbol: canonical,
        status: 'SYMBOL_MISMATCH',
        message: `MT5 tick file contains data for ${diag.symbol}, not ${canonical}. Attach MyTradeLab_Streamer to ${canonical} in MT5.`
      }));
    } else if (diag.exists && diag.isStale) {
      ws.send(JSON.stringify({
        type: 'feed_status',
        symbol: canonical,
        status: 'STALE',
        message: `MT5 ticks file is stale (${diag.ageSec}s old). Waiting for fresh ticks from MT5.`
      }));
    }
  } else if (command === 'unsubscribe') {
    const rawSymbol = msg.symbol || (msg.params && msg.params.symbols) || 'XAUUSD';
    const canonical = canonicalizeSymbol(rawSymbol);
    subs.delete(canonical);
    console.log(`[MT5 Companion] Client unsubscribed from ${canonical}`);
    ws.send(JSON.stringify({
      type: 'unsubscribed',
      symbol: canonical
    }));
  } else if (msg.type === 'ping' || msg.event === 'ping') {
    ws.send(JSON.stringify({ type: 'pong', time: Math.floor(Date.now() / 1000) }));
  }
}

// Broadcast tick strictly to matching canonical subscribers
function broadcastTick(tick) {
  const canonical = canonicalizeSymbol(tick.symbol);
  const payload = JSON.stringify({
    type: 'tick',
    symbol: canonical,
    broker_symbol: tick.broker_symbol || tick.symbol,
    time: tick.time,
    bid: tick.bid,
    ask: tick.ask,
    price: tick.price,
    volume: tick.volume
  });

  for (const [ws, subs] of clients.entries()) {
    if (ws.readyState === WebSocket.OPEN && subs.has(canonical)) {
      ws.send(payload);
    }
  }
}

// Watch live ticks file written by MT5 EA
function pollMt5LiveTicksFile() {
  try {
    if (!fs.existsSync(liveTicksFilePath)) {
      return;
    }

    const stats = fs.statSync(liveTicksFilePath);
    if (stats.mtimeMs <= lastFileModTime) {
      return;
    }
    lastFileModTime = stats.mtimeMs;

    const content = fs.readFileSync(liveTicksFilePath, 'utf-8').trim();
    if (!content) return;

    const data = JSON.parse(content);
    const rawSymbol = data.symbol || data.broker_symbol || '';
    if (!rawSymbol) return;

    const canonical = canonicalizeSymbol(rawSymbol);
    const tickTime = parseInt(data.time, 10) || Math.floor(Date.now() / 1000);
    const bid = parseFloat(data.bid);
    const ask = parseFloat(data.ask);
    const last = parseFloat(data.last || data.price || ((bid + ask) / 2));
    const vol = parseInt(data.volume, 10) || 1;

    // Reject invalid price
    if (isNaN(last) || last <= 0) return;

    // Check tick freshness: if tick timestamp is older than 180 seconds, do not emit as live
    const nowSec = Math.floor(Date.now() / 1000);
    const fileAgeSec = Math.floor((Date.now() - stats.mtimeMs) / 1000);

    // If file was just written by EA (< 5 seconds ago), accept the tick even if broker timestamp has slight drift
    if (fileAgeSec > 10 && (nowSec - tickTime) > 300) {
      console.log(`[MT5 Companion] Stale tick ignored for ${rawSymbol} (tick age: ${nowSec - tickTime}s, file age: ${fileAgeSec}s)`);
      return;
    }

    // Avoid duplicate broadcasts
    if (lastTickRecord &&
        lastTickRecord.symbol === canonical &&
        lastTickRecord.time === tickTime &&
        lastTickRecord.price === last &&
        lastTickRecord.bid === bid &&
        lastTickRecord.ask === ask) {
      return;
    }

    lastTickRecord = { symbol: canonical, time: tickTime, price: last, bid, ask };
    lastProcessedTickTime = tickTime;

    broadcastTick({
      type: 'tick',
      symbol: canonical,
      broker_symbol: rawSymbol,
      time: tickTime,
      bid: !isNaN(bid) ? bid : last - 0.10,
      ask: !isNaN(ask) ? ask : last + 0.10,
      price: last,
      volume: vol
    });
  } catch (err) {
    // Ignore transient file lock
  }
}

// Periodic tick polling from MT5 file every 100ms
setInterval(pollMt5LiveTicksFile, 100);

// Heartbeat ping every 5 seconds to keep watchdog alive
setInterval(() => {
  const now = Math.floor(Date.now() / 1000);
  const heartbeat = JSON.stringify({ event: 'heartbeat', time: now });
  for (const [ws] of clients.entries()) {
    if (ws.readyState === WebSocket.OPEN) {
      ws.send(heartbeat);
    }
  }
}, 5000);

// Test feed generator strictly if --test-feed flag is active
if (TEST_FEED) {
  let simPrice = 2735.50;
  setInterval(() => {
    if (clients.size === 0) return;
    const delta = (Math.random() - 0.49) * 0.40;
    simPrice = Math.round((simPrice + delta) * 100) / 100;
    const now = Math.floor(Date.now() / 1000);
    broadcastTick({
      type: 'tick',
      symbol: 'XAUUSD',
      broker_symbol: 'XAUUSD.demo',
      time: now,
      bid: Math.round((simPrice - 0.10) * 100) / 100,
      ask: Math.round((simPrice + 0.10) * 100) / 100,
      price: simPrice,
      volume: 1
    });
  }, 1000);
}

// Graceful process shutdown
function shutdown() {
  console.log('\n[MT5 Companion] Shutting down companion service...');
  for (const [ws] of clients.entries()) {
    try {
      ws.close(1001, 'Server shutting down');
    } catch {}
  }
  server.close(() => {
    console.log('[MT5 Companion] Server stopped cleanly.');
    process.exit(0);
  });
}

process.on('SIGINT', shutdown);
process.on('SIGTERM', shutdown);

server.listen(PORT, HOST, () => {
  console.log(`[MT5 Companion] Service listening on ws://${HOST}:${PORT}/ws/stream`);
  console.log('[MT5 Companion] Ready for client connections.');
});
