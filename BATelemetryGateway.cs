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
            TelemetryEntry?[] entries;
            int remotePort = Context.Request.RemoteEndPoint.Port;
            try
            {
                Context.Response.SendChunked = false;
                if (Context.Request.HttpMethod != "POST") return;
                entries = await JsonSerializer.DeserializeAsyncEnumerable<TelemetryEntry>(
                    Context.Request.InputStream, cancellationToken: Cancellation
                ).ToArrayAsync();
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
        }
    }
    public class TelemetryEntry
    {
        public required string Application { get; set; }
        public required string Key { get; set; }
        public required string Value { get; set; }
    }
}
