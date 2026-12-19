using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jellyfin.Plugin.DiscordInventory;

public sealed class DiscordPublisher
{
    private readonly DiscordWebhookClient _client;
    private readonly string _statePath;

    public DiscordPublisher(HttpClient httpClient, string webhookUrl, string dataDirectory)
    {
        _client = new DiscordWebhookClient(httpClient, webhookUrl);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(webhookUrl)));
        _statePath = Path.Combine(dataDirectory, $"discord-messages-{fingerprint}.json");
    }

    public async Task PublishAsync(IReadOnlyList<string> messages, IProgress<double> progress, CancellationToken cancellationToken)
    {
        if (messages.Count == 0 || messages.Any(message => string.IsNullOrEmpty(message) || message.Length > 2000))
            throw new ArgumentException("Inventory must contain nonempty Discord messages of at most 2,000 characters.", nameof(messages));
        Directory.CreateDirectory(Path.GetDirectoryName(_statePath)!);
        var ids = File.Exists(_statePath)
            ? JsonSerializer.Deserialize<List<string>>(await File.ReadAllTextAsync(_statePath, cancellationToken).ConfigureAwait(false))
                ?? throw new InvalidOperationException("Discord inventory state is empty or corrupt. Restore its backup.")
            : [];
        if (ids.Any(id => !DiscordWebhookClient.IsMessageId(id)) || ids.Distinct().Count() != ids.Count)
            throw new InvalidOperationException("Discord inventory state contains invalid or duplicate message IDs. Restore its backup.");

        for (var index = 0; index < messages.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index < ids.Count && await _client.EditAsync(ids[index], messages[index], cancellationToken).ConfigureAwait(false))
            {
                progress.Report(10 + 80.0 * (index + 1) / messages.Count);
                continue;
            }
            var id = await _client.CreateAsync(messages[index], cancellationToken).ConfigureAwait(false);
            if (index < ids.Count) ids[index] = id;
            else ids.Add(id);
            // Once Discord accepts a post, persist its ID even if cancellation arrives.
            await SaveAsync(ids).ConfigureAwait(false);
            progress.Report(10 + 80.0 * (index + 1) / messages.Count);
        }
        while (ids.Count > messages.Count)
        {
            await _client.DeleteAsync(ids[^1], cancellationToken).ConfigureAwait(false);
            ids.RemoveAt(ids.Count - 1);
            await SaveAsync(ids).ConfigureAwait(false);
        }
    }

    private async Task SaveAsync(List<string> ids)
    {
        var temporary = _statePath + ".tmp";
        await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(ids), CancellationToken.None).ConfigureAwait(false);
        File.Move(temporary, _statePath, overwrite: true);
    }
}
