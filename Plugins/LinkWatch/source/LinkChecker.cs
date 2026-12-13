using System.Net;

namespace LinkWatch
{
    public static class LinkChecker
    {
        public static async Task<CheckOutcome> CheckAsync(HttpClient client, string url, TimeSpan timeout)
        {
            if (!LinkRules.IsCheckable(url))
                return new CheckOutcome(0, "skipped");

            using var cancel = new CancellationTokenSource(timeout);
            var head = await SendAsync(client, HttpMethod.Head, url, HttpCompletionOption.ResponseHeadersRead, cancel.Token);
            if (head.Error == null && head.Status != (int)HttpStatusCode.MethodNotAllowed && head.Status != (int)HttpStatusCode.NotImplemented)
                return new CheckOutcome(head.Status, string.Empty);

            var get = await SendAsync(client, HttpMethod.Get, url, HttpCompletionOption.ResponseHeadersRead, cancel.Token);
            return get.Error == null ? new CheckOutcome(get.Status, string.Empty) : new CheckOutcome(0, get.Error);
        }

        private static async Task<(int Status, string? Error)> SendAsync(HttpClient client, HttpMethod method, string url, HttpCompletionOption option, CancellationToken token)
        {
            try
            {
                using var request = new HttpRequestMessage(method, url);
                using var response = await client.SendAsync(request, option, token);
                return ((int)response.StatusCode, null);
            }
            catch (OperationCanceledException)
            {
                return (0, "timeout");
            }
            catch (Exception ex)
            {
                return (0, ex.GetType().Name);
            }
        }
    }
}
