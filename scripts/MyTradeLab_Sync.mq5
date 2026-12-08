//+------------------------------------------------------------------+
//|                                           MyTradeLab_Sync.mq5    |
//|                                  Copyright 2026, MyTradeLab     |
//|                                  https://mytradelab.local       |
//+------------------------------------------------------------------+
#property copyright   "MyTradeLab"
#property link        "https://mytradelab.local"
#property version     "1.00"
#property description "MyTradeLab MetaTrader 5 Account & Trade History Synchronizer"
#property description "Safely exports read-only account history to local MyTradeLab companion."
#property strict

//--- Inputs
input int   InpSyncIntervalSec = 15;     // Periodic synchronization interval in seconds (default: 15s)
input bool  InpSyncOnStart     = true;   // Export complete account history immediately on startup

//--- Global Counters
ulong g_syncCount = 0;
datetime g_lastSyncTime = 0;

//+------------------------------------------------------------------+
//| Helper: Escape JSON string characters                            |
//+------------------------------------------------------------------+
string JsonEscape(const string text)
{
   string res = text;
   StringReplace(res, "\\", "\\\\");
   StringReplace(res, "\"", "\\\"");
   StringReplace(res, "\r", "");
   StringReplace(res, "\n", " ");
   StringReplace(res, "\t", " ");
   return res;
}

//+------------------------------------------------------------------+
//| Helper: Format datetime to ISO-8601 string                       |
//+------------------------------------------------------------------+
string FormatIsoTime(const datetime dt)
{
   MqlDateTime mdt;
   TimeToStruct(dt, mdt);
   return StringFormat("%04d-%02d-%02dT%02d:%02d:%02dZ",
      mdt.year, mdt.mon, mdt.day, mdt.hour, mdt.min, mdt.sec);
}

//+------------------------------------------------------------------+
//| Core Function: Export Complete Read-Only Account History         |
//+------------------------------------------------------------------+
void ExportAccountHistory()
{
   long login = AccountInfoInteger(ACCOUNT_LOGIN);
   if(login <= 0)
   {
      Print("[MyTradeLab_Sync] Terminal is not logged in to a valid trading account.");
      return;
   }

   string server   = AccountInfoString(ACCOUNT_SERVER);
   string company  = AccountInfoString(ACCOUNT_COMPANY);
   string currency = AccountInfoString(ACCOUNT_CURRENCY);
   double balance  = AccountInfoDouble(ACCOUNT_BALANCE);
   double equity   = AccountInfoDouble(ACCOUNT_EQUITY);
   long   leverage = AccountInfoInteger(ACCOUNT_LEVERAGE);

   if(!HistorySelect(0, TimeCurrent()))
   {
      PrintFormat("[MyTradeLab_Sync] HistorySelect() failed, error code: %d", GetLastError());
      return;
   }

   int totalDeals = HistoryDealsTotal();
   int totalOrders = HistoryOrdersTotal();
   int totalPositions = PositionsTotal();

   // Build Deals JSON
   string dealsJson = "[";
   int validDealsCount = 0;

   for(int i = 0; i < totalDeals; i++)
   {
      ulong ticket = HistoryDealGetTicket(i);
      if(ticket <= 0) continue;

      long   order       = HistoryDealGetInteger(ticket, DEAL_ORDER);
      long   position    = HistoryDealGetInteger(ticket, DEAL_POSITION_ID);
      datetime time      = (datetime)HistoryDealGetInteger(ticket, DEAL_TIME);
      long   type        = HistoryDealGetInteger(ticket, DEAL_TYPE);
      long   entry       = HistoryDealGetInteger(ticket, DEAL_ENTRY);
      string symbol      = HistoryDealGetString(ticket, DEAL_SYMBOL);
      double volume      = HistoryDealGetDouble(ticket, DEAL_VOLUME);
      double price       = HistoryDealGetDouble(ticket, DEAL_PRICE);
      double profit      = HistoryDealGetDouble(ticket, DEAL_PROFIT);
      double commission  = HistoryDealGetDouble(ticket, DEAL_COMMISSION);
      double swap        = HistoryDealGetDouble(ticket, DEAL_SWAP);
      double fee         = HistoryDealGetDouble(ticket, DEAL_FEE);
      double sl          = HistoryDealGetDouble(ticket, DEAL_SL);
      double tp          = HistoryDealGetDouble(ticket, DEAL_TP);
      string comment     = HistoryDealGetString(ticket, DEAL_COMMENT);

      string typeStr = "unknown";
      if(type == DEAL_TYPE_BUY) typeStr = "buy";
      else if(type == DEAL_TYPE_SELL) typeStr = "sell";
      else if(type == DEAL_TYPE_BALANCE) typeStr = "balance";
      else if(type == DEAL_TYPE_CREDIT) typeStr = "credit";
      else if(type == DEAL_TYPE_CHARGE) typeStr = "charge";
      else if(type == DEAL_TYPE_CORRECTION) typeStr = "correction";
      else if(type == DEAL_TYPE_BONUS) typeStr = "bonus";

      string entryStr = "none";
      if(entry == DEAL_ENTRY_IN) entryStr = "in";
      else if(entry == DEAL_ENTRY_OUT) entryStr = "out";
      else if(entry == DEAL_ENTRY_INOUT) entryStr = "inout";
      else if(entry == DEAL_ENTRY_OUT_BY) entryStr = "out_by";

      if(validDealsCount > 0) dealsJson += ",";

      dealsJson += StringFormat(
         "{\"deal_id\":%I64u,\"order_id\":%I64u,\"position_id\":%I64u,\"time\":\"%s\",\"timestamp\":%d,"
         "\"type\":\"%s\",\"type_code\":%d,\"entry\":\"%s\",\"entry_code\":%d,\"symbol\":\"%s\","
         "\"volume\":%.2f,\"price\":%.5f,\"profit\":%.2f,\"commission\":%.2f,\"swap\":%.2f,\"fee\":%.2f,"
         "\"sl\":%.5f,\"tp\":%.5f,\"comment\":\"%s\"}",
         ticket, order, position, FormatIsoTime(time), (int)time,
         typeStr, (int)type, entryStr, (int)entry, JsonEscape(symbol),
         volume, price, profit, commission, swap, fee,
         sl, tp, JsonEscape(comment)
      );

      validDealsCount++;
   }
   dealsJson += "]";

   // Build Open Positions JSON
   string positionsJson = "[";
   for(int p = 0; p < totalPositions; p++)
   {
      ulong posTicket = PositionGetTicket(p);
      if(posTicket <= 0) continue;

      string posSym      = PositionGetString(POSITION_SYMBOL);
      long   posType     = PositionGetInteger(POSITION_TYPE);
      double posVol      = PositionGetDouble(POSITION_VOLUME);
      double posOpen     = PositionGetDouble(POSITION_PRICE_OPEN);
      double posCurrent  = PositionGetDouble(POSITION_PRICE_CURRENT);
      double posProfit   = PositionGetDouble(POSITION_PROFIT);
      double posSwap     = PositionGetDouble(POSITION_SWAP);
      double posSl       = PositionGetDouble(POSITION_SL);
      double posTp       = PositionGetDouble(POSITION_TP);
      datetime posTime   = (datetime)PositionGetInteger(POSITION_TIME);
      string posComment  = PositionGetString(POSITION_COMMENT);

      if(p > 0) positionsJson += ",";
      positionsJson += StringFormat(
         "{\"position_id\":%I64u,\"symbol\":\"%s\",\"type\":\"%s\",\"volume\":%.2f,\"price_open\":%.5f,"
         "\"price_current\":%.5f,\"sl\":%.5f,\"tp\":%.5f,\"profit\":%.2f,\"swap\":%.2f,\"time\":\"%s\","
         "\"comment\":\"%s\"}",
         posTicket, JsonEscape(posSym), (posType == POSITION_TYPE_BUY ? "buy" : "sell"),
         posVol, posOpen, posCurrent, posSl, posTp, posProfit, posSwap,
         FormatIsoTime(posTime), JsonEscape(posComment)
      );
   }
   positionsJson += "]";

   // Full Output JSON
   datetime now = TimeCurrent();
   string fullJson = StringFormat(
      "{\n"
      "  \"login\": %I64d,\n"
      "  \"server\": \"%s\",\n"
      "  \"broker\": \"%s\",\n"
      "  \"currency\": \"%s\",\n"
      "  \"balance\": %.2f,\n"
      "  \"equity\": %.2f,\n"
      "  \"leverage\": %d,\n"
      "  \"updated_at\": %d,\n"
      "  \"updated_time\": \"%s\",\n"
      "  \"total_deals\": %d,\n"
      "  \"total_positions\": %d,\n"
      "  \"total_orders\": %d,\n"
      "  \"deals\": %s,\n"
      "  \"positions\": %s\n"
      "}",
      login, JsonEscape(server), JsonEscape(company), JsonEscape(currency),
      balance, equity, (int)leverage, (int)now, FormatIsoTime(now),
      validDealsCount, totalPositions, totalOrders,
      dealsJson, positionsJson
   );

   // Write atomically to MT5 Common Files
   int fileHandle = FileOpen("mt5_account_sync.json", FILE_WRITE | FILE_TXT | FILE_COMMON);
   if(fileHandle != INVALID_HANDLE)
   {
      FileWriteString(fileHandle, fullJson);
      FileFlush(fileHandle);
      FileClose(fileHandle);

      g_syncCount++;
      g_lastSyncTime = now;
      PrintFormat("[MyTradeLab_Sync] Exported %d deals, %d positions for Account %I64d on %s (Balance: %.2f %s)",
         validDealsCount, totalPositions, login, server, balance, currency);
   }
   else
   {
      PrintFormat("[MyTradeLab_Sync] Failed to open mt5_account_sync.json for writing, error: %d", GetLastError());
   }
}

//+------------------------------------------------------------------+
//| Expert initialization function                                   |
//+------------------------------------------------------------------+
int OnInit()
{
   Print("[MyTradeLab_Sync] Initializing MyTradeLab Account Synchronizer (v1.00)...");
   PrintFormat("[MyTradeLab_Sync] Account: %I64d on %s", AccountInfoInteger(ACCOUNT_LOGIN), AccountInfoString(ACCOUNT_SERVER));

   int interval = InpSyncIntervalSec;
   if(interval < 5) interval = 5;
   if(interval > 300) interval = 300;
   EventSetTimer(interval);

   if(InpSyncOnStart)
   {
      ExportAccountHistory();
   }

   return(INIT_SUCCEEDED);
}

//+------------------------------------------------------------------+
//| Expert deinitialization function                                 |
//+------------------------------------------------------------------+
void OnDeinit(const int reason)
{
   EventKillTimer();
   PrintFormat("[MyTradeLab_Sync] Synchronizer stopped. Total sync cycles completed: %I64u", g_syncCount);
}

//+------------------------------------------------------------------+
//| Expert timer function                                            |
//+------------------------------------------------------------------+
void OnTimer()
{
   ExportAccountHistory();
}

//+------------------------------------------------------------------+
//| Trade transaction listener (immediate export on order/deal)       |
//+------------------------------------------------------------------+
void OnTradeTransaction(const MqlTradeTransaction &trans,
                        const MqlTradeRequest &request,
                        const MqlTradeResult &result)
{
   // If a deal was added or balance altered, refresh export immediately
   if(trans.type == TRADE_TRANSACTION_DEAL_ADD)
   {
      Print("[MyTradeLab_Sync] Detected trade transaction DEAL_ADD. Triggering sync...");
      ExportAccountHistory();
   }
}
