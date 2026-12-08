using System.Data.Entity;

namespace Project
{
    public class MyTradeLabContext : DbContext
    {
        public MyTradeLabContext() : base("name=MyTradeLabConnection")
        {
            System.Data.Entity.Database.SetInitializer<MyTradeLabContext>(null);
        }

        public MyTradeLabContext(string nameOrConnectionString) : base(nameOrConnectionString)
        {
            System.Data.Entity.Database.SetInitializer<MyTradeLabContext>(null);
        }

        public virtual DbSet<TradingAccount> TradingAccounts { get; set; }
        public virtual DbSet<Trade> Trades { get; set; }
        public virtual DbSet<Strategy> Strategies { get; set; }
        public virtual DbSet<StrategyVersion> StrategyVersions { get; set; }
        public virtual DbSet<StrategyRule> StrategyRules { get; set; }
        public virtual DbSet<StrategyVersionAudit> StrategyVersionAudits { get; set; }
        public virtual DbSet<StrategyInterpretationLog> StrategyInterpretationLogs { get; set; }
        public virtual DbSet<AccountRule> AccountRules { get; set; }
        public virtual DbSet<MetaApiAccount> MetaApiAccounts { get; set; }
        public virtual DbSet<Mt5Deal> Mt5Deals { get; set; }
        public virtual DbSet<Mt5Order> Mt5Orders { get; set; }
        public virtual DbSet<Mt5Position> Mt5Positions { get; set; }
        public virtual DbSet<AccountSnapshot> AccountSnapshots { get; set; }
        public virtual DbSet<SyncHistory> SyncHistories { get; set; }
        public virtual DbSet<PreMarketPlan> PreMarketPlans { get; set; }
        public virtual DbSet<Reflection> Reflections { get; set; }
        public virtual DbSet<StudyEntry> StudyEntries { get; set; }
        public virtual DbSet<TradingGoal> TradingGoals { get; set; }
        public virtual DbSet<TradingGoalChecklistItem> TradingGoalChecklistItems { get; set; }
        public virtual DbSet<SystemChecklistCriterion> SystemChecklistCriteria { get; set; }
        public virtual DbSet<DeltaExchangeAccount> DeltaExchangeAccounts { get; set; }
        public virtual DbSet<DeltaExchangeFill> DeltaExchangeFills { get; set; }
        public virtual DbSet<DeltaExchangePosition> DeltaExchangePositions { get; set; }

        protected override void OnModelCreating(DbModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Audit records must never be cascade-deleted when a StrategyVersion is deleted
            modelBuilder.Entity<StrategyVersionAudit>()
                .HasRequired(a => a.StrategyVersion)
                .WithMany(v => v.Audits)
                .HasForeignKey(a => a.StrategyVersionId)
                .WillCascadeOnDelete(false);

            // StrategyVersion records are not cascade-deleted when Strategy is deleted (matches SQL FK_StrategyVersion_Strategy NO ACTION)
            modelBuilder.Entity<StrategyVersion>()
                .HasRequired(v => v.Strategy)
                .WithMany(s => s.Versions)
                .HasForeignKey(v => v.StrategyId)
                .WillCascadeOnDelete(false);

            // StrategyRule records cascade-delete when parent StrategyVersion is deleted (matches SQL FK_StrategyRule_StrategyVersion CASCADE)
            modelBuilder.Entity<StrategyRule>()
                .HasRequired(r => r.StrategyVersion)
                .WithMany(v => v.Rules)
                .HasForeignKey(r => r.StrategyVersionId)
                .WillCascadeOnDelete(true);
        }
    }
}
