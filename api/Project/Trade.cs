using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("Trade")]
    public partial class Trade
    {
        [Key]
        public int TradeId { get; set; }
        public Nullable<long> TicketId { get; set; }
        public int TradingAccountId { get; set; }
        public string Symbol { get; set; }
        public byte TradeType { get; set; } // 1=Buy, 2=Sell
        public decimal Volume { get; set; }
        public decimal OpenPrice { get; set; }
        public Nullable<decimal> ClosePrice { get; set; }
        public Nullable<decimal> StopLoss { get; set; }
        public Nullable<decimal> TakeProfit { get; set; }
        public System.DateTime OpenTime { get; set; }
        public Nullable<System.DateTime> CloseTime { get; set; }
        public decimal Commission { get; set; }
        public decimal Swap { get; set; }
        public decimal NetProfit { get; set; }
        public Nullable<decimal> RMultiple { get; set; }
        public string SetupStrategy { get; set; }
        public string SessionName { get; set; }
        public string ScreenshotUrl { get; set; }
        public string Notes { get; set; }
        public byte Status { get; set; }
        public Nullable<int> CreatedBy { get; set; }
        public Nullable<System.DateTime> CreatedDate { get; set; }
        public Nullable<int> UpdatedBy { get; set; }
        public Nullable<System.DateTime> UpdatedDate { get; set; }

        // Additive columns for MT5 & MetaApi Trade Aggregation Engine
        public Nullable<long> PositionTicket { get; set; }
        public decimal GrossProfit { get; set; }
        public decimal Fee { get; set; }
        public Nullable<decimal> EntryVolume { get; set; }
        public Nullable<decimal> ExitVolume { get; set; }
        public Nullable<decimal> RemainingVolume { get; set; }
        public Nullable<long> TradeDurationSeconds { get; set; }
        public bool IsAggregated { get; set; }
        public bool IsIncomplete { get; set; }
        public string Source { get; set; } = "Manual"; // "Manual", "MetaApi", "LocalMT5", "CSV"
        public string ProviderPositionId { get; set; }
        public string ExitDetailsJson { get; set; }

        // Gemini AI Behavioral Coach fields
        public Nullable<int> StrategyId { get; set; }
        public string MistakeTags { get; set; }

        // Professional Trading Journal & Platform extensions
        public Nullable<int> PreMarketPlanId { get; set; }
        public string Protocol { get; set; } // LRLRC, HRLRC
        public Nullable<int> PerformanceRating { get; set; } // 1-10
        public string RiskChecklistJson { get; set; }
        public string TradeChecklistJson { get; set; }
        public string Confluences { get; set; }
        public string TradeManagement { get; set; }
        public string TradeNotes { get; set; }

        [ForeignKey("TradingAccountId")]
        public virtual TradingAccount TradingAccount { get; set; }

        [ForeignKey("StrategyId")]
        public virtual Strategy Strategy { get; set; }

        [ForeignKey("PreMarketPlanId")]
        public virtual PreMarketPlan PreMarketPlan { get; set; }
    }
}
