using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Project
{
    [Table("TradingAccount")]
    public partial class TradingAccount
    {
        public TradingAccount()
        {
            this.Trades = new HashSet<Trade>();
            this.AccountRules = new HashSet<AccountRule>();
            this.Mt5Deals = new HashSet<Mt5Deal>();
            this.Mt5Orders = new HashSet<Mt5Order>();
            this.Mt5Positions = new HashSet<Mt5Position>();
            this.AccountSnapshots = new HashSet<AccountSnapshot>();
            this.SyncHistories = new HashSet<SyncHistory>();
            this.PreMarketPlans = new HashSet<PreMarketPlan>();
            this.Reflections = new HashSet<Reflection>();
            this.StudyEntries = new HashSet<StudyEntry>();
            this.TradingGoals = new HashSet<TradingGoal>();
        }

        [Key]
        public int TradingAccountId { get; set; }
        public string AccountName { get; set; }
        public string Broker { get; set; }
        public string AccountNumber { get; set; }
        public string ServerName { get; set; }
        public byte AccountType { get; set; }
        public decimal InitialBalance { get; set; }
        public decimal CurrentBalance { get; set; }
        public decimal CurrentEquity { get; set; }
        public string Currency { get; set; }
        public byte Status { get; set; }
        public Nullable<int> CreatedBy { get; set; }
        public Nullable<System.DateTime> CreatedDate { get; set; }
        public Nullable<int> UpdatedBy { get; set; }
        public Nullable<System.DateTime> UpdatedDate { get; set; }

        // Additive columns for MT5 & MetaApi Cloud
        public string Provider { get; set; } = "Local";
        public string MetaApiAccountId { get; set; }
        public string Platform { get; set; } = "MT5";
        public Nullable<int> Leverage { get; set; } = 100;
        public decimal Margin { get; set; }
        public decimal FreeMargin { get; set; }
        public Nullable<decimal> MarginLevel { get; set; }
        public decimal FloatingProfit { get; set; }
        public string ConnectionStatus { get; set; } = "DISCONNECTED";
        public Nullable<System.DateTime> LastSyncTimeUtc { get; set; }

        public virtual ICollection<Trade> Trades { get; set; }
        public virtual ICollection<AccountRule> AccountRules { get; set; }
        public virtual ICollection<Mt5Deal> Mt5Deals { get; set; }
        public virtual ICollection<Mt5Order> Mt5Orders { get; set; }
        public virtual ICollection<Mt5Position> Mt5Positions { get; set; }
        public virtual ICollection<AccountSnapshot> AccountSnapshots { get; set; }
        public virtual ICollection<SyncHistory> SyncHistories { get; set; }
        public virtual ICollection<PreMarketPlan> PreMarketPlans { get; set; }
        public virtual ICollection<Reflection> Reflections { get; set; }
        public virtual ICollection<StudyEntry> StudyEntries { get; set; }
        public virtual ICollection<TradingGoal> TradingGoals { get; set; }
    }
}
