using System;

namespace Project
{
    public class InstrumentSpecification
    {
        public string Broker { get; set; }
        public string Exchange { get; set; }
        public string Symbol { get; set; }
        public decimal ContractSize { get; set; }
        public decimal TickSize { get; set; }
        public decimal? TickValue { get; set; }
        public decimal VolumeStep { get; set; } = 0.01m;
        public decimal MinimumVolume { get; set; } = 0.01m;
        public decimal MaximumVolume { get; set; } = 100.0m;
        public string ProfitCurrency { get; set; } = "USD";
        public string AccountCurrency { get; set; } = "USD";
        public string MarginCurrency { get; set; }
        public decimal? InitialMargin { get; set; }
        public decimal? MaintenanceMargin { get; set; }
        public string MetadataSource { get; set; } = "UNVERIFIED";
        public DateTime? MetadataVerificationTimestampUtc { get; set; }
        public bool IsVerified { get; set; }
    }

    public class InstrumentSpecificationResult
    {
        public bool IsAvailable { get; set; }
        public string StatusMessage { get; set; }
        public InstrumentSpecification Specification { get; set; }
        public decimal ContractSize => Specification?.ContractSize ?? 0m;
        public decimal TickSize => Specification?.TickSize ?? 0m;
        public decimal? TickValue => Specification?.TickValue;

        public static InstrumentSpecificationResult Available(InstrumentSpecification spec, string message = "Verified specification")
        {
            return new InstrumentSpecificationResult
            {
                IsAvailable = true,
                StatusMessage = message,
                Specification = spec
            };
        }

        public static InstrumentSpecificationResult Unavailable(string message)
        {
            return new InstrumentSpecificationResult
            {
                IsAvailable = false,
                StatusMessage = message ?? "Calculation Unavailable: Unverified broker specifications",
                Specification = null
            };
        }
    }
}
