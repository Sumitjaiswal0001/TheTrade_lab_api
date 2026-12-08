using System;

namespace ProjectAPI.Models.MarketData
{
    public enum DataProvenance
    {
        Unknown = 0,
        BrokerHistorical = 1,
        BrokerLive = 2,
        UserImported = 3,
        SyntheticBrownian = 4
    }
}
