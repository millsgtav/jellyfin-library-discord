using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DiscordInventory;

public sealed class InventoryService(ILibraryManager libraryManager, ILogger<InventoryService> logger) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HttpClient _httpClient = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    public async Task PublishAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var plugin = Plugin.Instance ?? throw new InvalidOperationException("Discord inventory plugin is not initialized.");
            var url = plugin.Configuration.WebhookUrl.Trim();
            DiscordWebhookClient.ValidateUrl(url);
            if (libraryManager.IsScanRunning)
                throw new InvalidOperationException("A library scan is running. Run the inventory task after the scan completes.");
            progress.Report(0);
            var entries = new List<InventoryEntry>();
            var items = libraryManager.GetItemList(new InternalItemsQuery
            {
                Recursive = true,
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Series],
                IsVirtualItem = false,
                EnableTotalRecordCount = false
            });
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (item is Movie) entries.Add(new(InventoryKind.Movie, item.Name, item.ProductionYear));
                else if (item is Series) entries.Add(new(InventoryKind.Series, item.Name, item.ProductionYear));
            }
            if (libraryManager.IsScanRunning)
                throw new InvalidOperationException("A library scan started during export. Run the inventory task after the scan completes.");
            var messages = InventoryFormatter.Format(entries, DateTimeOffset.UtcNow);
            progress.Report(10);
            var publisher = new DiscordPublisher(_httpClient, url, plugin.StateDirectory);
            await publisher.PublishAsync(messages, progress, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Discord inventory refreshed: {Items} library items in {Messages} messages.", entries.Count, messages.Count);
            progress.Report(100);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _gate.Dispose();
    }
}
