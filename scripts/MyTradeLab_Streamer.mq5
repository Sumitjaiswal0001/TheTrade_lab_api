//+------------------------------------------------------------------+
//|                                        MyTradeLab_Streamer.mq5   |
//|                                  Copyright 2026, MyTradeLab     |
//|                                  https://mytradelab.local       |
//+------------------------------------------------------------------+
#property copyright   "MyTradeLab"
#property link        "https://mytradelab.local"
#property version     "1.10"
#property description "MyTradeLab MetaTrader 5 Real-Time Market Data Streamer"
#property description "Streams verified live ticks to local companion service via Terminal Common Files."
#property strict

//--- Inputs
input string   InpSymbol           = "XAUUSD"; // Primary symbol to stream (default: XAUUSD)
input bool     InpAutoDetectSymbol = false;    // Use chart symbol if true, or target symbol if false
input int      InpTimerIntervalMs  = 200;      // Tick polling timer interval in milliseconds (default: 200ms)

//--- Global State
string   g_streamSymbol = "XAUUSD";
string   g_brokerSymbol = "XAUUSD";
datetime g_lastTickTime = 0;
double   g_lastBid      = 0.0;
double   g_lastAsk      = 0.0;
double   g_lastPrice    = 0.0;
ulong    g_lastVolume   = 0;
ulong    g_ticksWritten = 0;

// Gold aliases in order of broker prevalence
string g_goldAliases[] = { "XAUUSD", "GOLD", "XAUUSDm", "XAUUSD.a", "XAUUSD.raw", "XAUUSD.pro", "XAU/USD" };

//+------------------------------------------------------------------+
//| Helper: Find matching broker symbol for Gold                     |
//+------------------------------------------------------------------+
string ResolveBrokerSymbol(const string requested)
{
   // If requested symbol is selected and has price, use it directly
   if(SymbolSelect(requested, true))
   {
      MqlTick testTick;
      if(SymbolInfoTick(requested, testTick) && (testTick.bid > 0 || testTick.ask > 0))
      {
         return requested;
      }
   }

   // Search through known aliases if requested is Gold
   string upperReq = requested;
   StringToUpper(upperReq);
   if(StringFind(upperReq, "XAU") >= 0 || StringFind(upperReq, "GOLD") >= 0)
   {
      int totalAliases = ArraySize(g_goldAliases);
      for(int i = 0; i < totalAliases; i++)
      {
         string alias = g_goldAliases[i];
         if(SymbolSelect(alias, true))
         {
            MqlTick testTick;
            if(SymbolInfoTick(alias, testTick) && (testTick.bid > 0 || testTick.ask > 0))
            {
               PrintFormat("[MyTradeLab] Resolved Gold alias: '%s' -> '%s'", requested, alias);
               return alias;
            }
         }
      }
   }

   return requested;
}

//+------------------------------------------------------------------+
//| Expert initialization function                                   |
//+------------------------------------------------------------------+
int OnInit()
{
   if(InpAutoDetectSymbol)
   {
      g_streamSymbol = _Symbol;
   }
   else
   {
      g_streamSymbol = InpSymbol;
   }

   // Resolve exact broker symbol in Market Watch
   g_brokerSymbol = ResolveBrokerSymbol(g_streamSymbol);
   SymbolSelect(g_brokerSymbol, true);

   PrintFormat("[MyTradeLab] Streamer v1.10 initialized.");
   PrintFormat("[MyTradeLab] Target Symbol: %s (Broker Symbol: %s)", g_streamSymbol, g_brokerSymbol);
   PrintFormat("[MyTradeLab] Output path: Terminal/Common/Files/mt5_live_ticks.json");

   // Set fast millisecond timer so ticks stream even if attached to another chart
   int interval = InpTimerIntervalMs;
   if(interval < 50) interval = 50;
   if(interval > 2000) interval = 2000;
   EventSetMillisecondTimer(interval);

   // Write initial tick immediately
   WriteCurrentTick(true);
   return(INIT_SUCCEEDED);
}

//+------------------------------------------------------------------+
//| Expert deinitialization function                                 |
//+------------------------------------------------------------------+
void OnDeinit(const int reason)
{
   EventKillTimer();
   PrintFormat("[MyTradeLab] Streamer stopped (total ticks written: %I64u). Reason: %d", g_ticksWritten, reason);
}

//+------------------------------------------------------------------+
//| Expert timer function (fires at configured millisecond interval)  |
//+------------------------------------------------------------------+
void OnTimer()
{
   WriteCurrentTick(false);
}

//+------------------------------------------------------------------+
//| Expert tick function (fires when active chart receives tick)     |
//+------------------------------------------------------------------+
void OnTick()
{
   WriteCurrentTick(false);
}

//+------------------------------------------------------------------+
//| Write current tick to Common Files folder                         |
//+------------------------------------------------------------------+
void WriteCurrentTick(const bool forceWrite)
{
   MqlTick tick;
   if(!SymbolInfoTick(g_brokerSymbol, tick))
   {
      return;
   }

   // Validate price data
   if(tick.bid <= 0.0 && tick.ask <= 0.0)
   {
      return;
   }

   double mid = (tick.bid > 0 && tick.ask > 0) ? ((tick.bid + tick.ask) / 2.0) : (tick.bid > 0 ? tick.bid : tick.ask);
   double last = (tick.last > 0.0) ? tick.last : mid;
   ulong vol = (tick.volume > 0) ? tick.volume : 1;

   // Only write if price, time, or volume changed (unless forced on init)
   if(!forceWrite && 
      tick.time == g_lastTickTime && 
      tick.bid == g_lastBid && 
      tick.ask == g_lastAsk && 
      last == g_lastPrice &&
      vol == g_lastVolume)
   {
      return;
   }

   g_lastTickTime = tick.time;
   g_lastBid      = tick.bid;
   g_lastAsk      = tick.ask;
   g_lastPrice    = last;
   g_lastVolume   = vol;

   int fileHandle = FileOpen("mt5_live_ticks.json", FILE_WRITE | FILE_TXT | FILE_COMMON);
   if(fileHandle != INVALID_HANDLE)
   {
      // Format clean JSON strictly with canonical and broker symbol
      string json = StringFormat(
         "{\"symbol\":\"%s\",\"broker_symbol\":\"%s\",\"time\":%d,\"bid\":%.3f,\"ask\":%.3f,\"last\":%.3f,\"volume\":%I64u,\"updated_at\":%d}",
         g_streamSymbol,
         g_brokerSymbol,
         (int)tick.time,
         tick.bid,
         tick.ask,
         last,
         vol,
         (int)TimeCurrent()
      );

      FileWriteString(fileHandle, json);
      FileFlush(fileHandle);
      FileClose(fileHandle);
      g_ticksWritten++;
   }
}
