using Google.Apis.Util.Store;
using MetaChatbot.Services;
using System;
using System.Threading.Tasks;

public class MongoDbTokenDataStore : IDataStore
{
    private readonly MongoDbService _mongoDbService;
    private readonly string _companyId;

    public MongoDbTokenDataStore(MongoDbService mongoDbService, string companyId)
    {
        _mongoDbService = mongoDbService;
        _companyId = companyId;
    }

    public async Task StoreAsync<T>(string key, T value)
    {
        if (value is Google.Apis.Auth.OAuth2.Responses.TokenResponse token)
        {
            await _mongoDbService.SaveGoogleCalendarTokensAsync(
                _companyId,
                token.AccessToken,
                token.RefreshToken,
                token.ExpiresInSeconds.HasValue
                    ? DateTime.UtcNow.AddSeconds(token.ExpiresInSeconds.Value)
                    : DateTime.UtcNow.AddHours(1)
            );
        }
        else
        {
            throw new InvalidOperationException("Unexpected token type in StoreAsync");
        }
    }

    public Task DeleteAsync<T>(string key)
    {
        // Optionally implement token deletion
        return Task.CompletedTask;
    }

    public async Task<T> GetAsync<T>(string key)
    {
        if (typeof(T) == typeof(Google.Apis.Auth.OAuth2.Responses.TokenResponse))
        {
            var company = await _mongoDbService.GetCompanyByIdAsync(_companyId);

            if (company == null ||
                string.IsNullOrEmpty(company.GoogleCalendarAccessToken) ||
                string.IsNullOrEmpty(company.GoogleCalendarRefreshToken))
            {
                return default;
            }

            var token = new Google.Apis.Auth.OAuth2.Responses.TokenResponse
            {
                AccessToken = company.GoogleCalendarAccessToken,
                RefreshToken = company.GoogleCalendarRefreshToken,
                IssuedUtc = DateTime.UtcNow,
                ExpiresInSeconds = (long?)(company.GoogleCalendarTokenExpiry - DateTime.UtcNow)?.TotalSeconds
            };

            return (T)(object)token;
        }

        return default;
    }

    public Task ClearAsync()
    {
        // Optionally implement token clearing
        return Task.CompletedTask;
    }
}
