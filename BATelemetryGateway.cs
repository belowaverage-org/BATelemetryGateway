using belowaverage.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace belowaverage.Service
{
    internal class BATelemetryGateway(ILogger<BATelemetryGateway> Logger, Helper Helper) : BackgroundService
    {
        private Uri ZabbixApiUri = new(Helper.GetConfigOption("ZBX_APIURL"));
        private string ZabbixApiKey = Helper.GetConfigOption("ZBX_APIKEY");
        private HttpClient Client = new();
        private HttpListener Listener = new();

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            Logger.LogInformation("Starting BATelemetryGateway...");
            Client.DefaultRequestHeaders.Add("Authorization", $"Bearer {ZabbixApiKey}");
            Listener.Prefixes.Add("http://+:80/");
            Listener.Start();
            stoppingToken.Register(() => Listener.Stop());
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    _ = ProcessRequest(await Listener.GetContextAsync(), stoppingToken);
                }
                catch
                {
                    if (stoppingToken.IsCancellationRequested)
                    {
                        Logger.LogInformation("Listener aborted due to stop request...");
                    }
                }
            }
            Logger.LogInformation("Stopped.");
        }
        private async Task ProcessRequest(HttpListenerContext Context, CancellationToken Cancellation)
        {
            TelemetryEntry?[] entries = [];
            int remotePort = Context.Request.RemoteEndPoint.Port;
            try
            {
                Context.Response.SendChunked = false;
                if (Context.Request.HttpMethod != "POST") return;
                entries = await JsonSerializer.DeserializeAsyncEnumerable<TelemetryEntry>(
                    Context.Request.InputStream, cancellationToken: Cancellation
                ).ToArrayAsync(Cancellation);
            }
            catch
            {
                Logger.LogWarning(remotePort, "Recieved malformed request.");
            }
            finally
            {
                await Context.Response.OutputStream.FlushAsync();
                Context.Response.Close();
            }

            //Check for rate limits.
            //Check for max value lengths.
            //Check for allowed host and key. (Regex from config option

            ZabbixPushMessage zMessage = new();
            foreach (TelemetryEntry? entry in entries)
            {
                if (entry == null) continue;
                zMessage.Params.Add(new()
                {
                    Host = entry.Application,
                    Key = entry.Key,
                    Value = entry.Value
                });
            }
            string request = JsonSerializer.Serialize(zMessage);
            StringContent content = new StringContent(request);
            content.Headers.ContentType?.MediaType = "application/json-rpc";
            Logger.LogInformation(remotePort, "Request: {Message}.", JsonSerializer.Serialize(zMessage));
            HttpResponseMessage result =  await Client.PostAsync(ZabbixApiUri, content, Cancellation);
            Logger.LogInformation(remotePort, "Response: {Message}.", await result.Content.ReadAsStringAsync(Cancellation));
        }
    }
    public class ZabbixPushMessage
    {
        [JsonPropertyName("jsonrpc")]
        public string JsonRPC { get; set; } = "2.0";
        [JsonPropertyName("method")]
        public string Method { get; set; } = "history.push";
        [JsonPropertyName("params")]
        public List<ZabbixPushParam> Params { get; set; } = new();
        [JsonPropertyName("id")]
        public int ID { get; set; } = 1;
    }
    public class ZabbixPushParam
    {
        [JsonPropertyName("host")]
        public required string Host { get; set; }
        [JsonPropertyName("key")]
        public required string Key { get; set; }
        [JsonPropertyName("value")]
        public required string Value { get; set; }
    }
    public class TelemetryEntry
    {
        public required string Application { get; set; }
        public required string Key { get; set; }
        public required string Value { get; set; }
    }
}
