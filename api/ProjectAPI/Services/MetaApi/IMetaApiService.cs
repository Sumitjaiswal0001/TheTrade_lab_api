using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Project.MetaApi;

namespace ProjectAPI.Services.MetaApi
{
    public interface IMetaApiService
    {
        Task<MetaApiAccountResponse> CreateAccountAsync(MetaApiCreateAccountRequest request);
        Task<MetaApiAccountResponse> GetAccountAsync(string accountId);
        Task<List<MetaApiAccountResponse>> GetAccountsAsync();
        Task DeployAccountAsync(string accountId);
        Task UndeployAccountAsync(string accountId);
        Task<MetaApiAccountInformation> GetAccountInformationAsync(string accountId, string region = null);
        Task<List<MetaApiPositionDto>> GetPositionsAsync(string accountId, string region = null);
        Task<List<MetaApiOrderDto>> GetOrdersAsync(string accountId, string region = null);
        Task<List<MetaApiDealDto>> GetHistoricalDealsAsync(string accountId, string region, DateTime startTimeUtc, DateTime endTimeUtc, int offset = 0, int limit = 500);
        Task<List<MetaApiOrderDto>> GetHistoricalOrdersAsync(string accountId, string region, DateTime startTimeUtc, DateTime endTimeUtc, int offset = 0, int limit = 500);
    }
}
