namespace MetaChatbot.Services
{
    public static class RateLimitedRequester
    {
        private static DateTime _lastRequestTime = DateTime.MinValue;
        private static readonly SemaphoreSlim _rateLimitLock = new(1, 1);

        public static async Task<HttpResponseMessage> RetryWithFixedDelay(Func<Task<HttpResponseMessage>> operation, int maxRetries = 10)
        {
            int retryCount = 0;

            while (retryCount < maxRetries)
            {
                await _rateLimitLock.WaitAsync();
                try
                {
                    var now = DateTime.UtcNow;
                    var elapsed = now - _lastRequestTime;
                    if (elapsed.TotalMilliseconds < 1000)
                    {
                        int waitTime = 1000 - (int)elapsed.TotalMilliseconds;
                        await Task.Delay(waitTime);
                    }

                    _lastRequestTime = DateTime.UtcNow;
                }
                finally
                {
                    _rateLimitLock.Release();
                }

                HttpResponseMessage response = await operation();

                if (response.IsSuccessStatusCode)
                    return response;

                if ((int)response.StatusCode == 429 || (int)response.StatusCode >= 500)
                {
                    Console.WriteLine($"\n(RateLimitedRequester) Transient error: {response.StatusCode}. Retrying in 1000 ms...");
                    await Task.Delay(1000); // always wait 1s between retries
                    retryCount++;
                }
                else
                {
                    return response;
                }
            }

            throw new Exception("Max retries exceeded.");
        }

    }

}
