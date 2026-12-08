using System.Collections.Generic;
using System.Threading.Tasks;
using Project.DeltaExchange;

namespace ProjectAPI.Services.DeltaExchange
{
    public interface IDeltaExchangeService
    {
        string EnvironmentName { get; }
        string BaseUrl { get; }

        Task<DeltaApiResponse<DeltaProfile>> ValidateConnectionAsync(string apiKey, string apiSecret);
        Task<DeltaApiResponse<List<DeltaWalletBalance>>> GetBalancesAsync(string apiKey, string apiSecret);
        Task<DeltaApiResponse<List<DeltaPosition>>> GetPositionsAsync(string apiKey, string apiSecret);
        Task<DeltaApiResponse<List<DeltaOrder>>> GetOrdersAsync(string apiKey, string apiSecret, string state = "closed", int pageSize = 50, string after = null, string before = null);
        Task<DeltaApiResponse<List<DeltaOrder>>> GetActiveOrdersAsync(string apiKey, string apiSecret);
        Task<DeltaApiResponse<List<DeltaFill>>> GetFillsAsync(string apiKey, string apiSecret, string symbol = null, string after = null, string before = null, int pageSize = 50);
        Task<DeltaApiResponse<List<DeltaProduct>>> GetProductsAsync();
        Task<DeltaApiResponse<DeltaTicker>> GetTickerAsync(string symbol);
        Task<DeltaApiResponse<List<DeltaTicker>>> GetAllTickersAsync();
        Task<DeltaApiResponse<DeltaL2OrderBook>> GetL2OrderBookAsync(string symbol);
        Task<string> GetCandlesAsync(string symbol, string resolution, long start, long end);
    }
}
