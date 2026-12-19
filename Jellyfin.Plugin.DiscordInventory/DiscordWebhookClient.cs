using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.DiscordInventory;

public sealed partial class DiscordWebhookClient(HttpClient httpClient, string webhookUrl)
{
    private readonly Uri _endpoint = ValidateUrl(webhookUrl);

    public static Uri ValidateUrl(string value)
    {
        if (!WebhookPattern().IsMatch(value))
            throw new InvalidOperationException("Configure a valid HTTPS Discord webhook URL in the plugin settings.");
        return new Uri(value);
    }

    public async Task<string> CreateAsync(string content, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Post, "?wait=true", content, cancellationToken).ConfigureAwait(false);
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!json.RootElement.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
            !IsMessageId(id.GetString()))
            throw new InvalidOperationException("Discord accepted a post but returned no valid message ID. Check the channel before retrying.");
        return id.GetString()!;
    }

    public async Task<bool> EditAsync(string id, string content, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Patch, $"/messages/{CheckedId(id)}", content, cancellationToken).ConfigureAwait(false);
        return response.StatusCode != HttpStatusCode.NotFound;
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"/messages/{CheckedId(id)}", null, cancellationToken).ConfigureAwait(false);
    }

    public static bool IsMessageId(string? id) =>
        !string.IsNullOrEmpty(id) && id.Length <= 20 && id.All(char.IsAsciiDigit);

    private static string CheckedId(string id) => IsMessageId(id) ? id :
        throw new InvalidOperationException("Stored Discord message IDs are invalid; restore the plugin's state backup.");

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string suffix, string? content, CancellationToken cancellationToken)
    {
        if (content is not null && (content.Length == 0 || content.Length > 2000))
            throw new ArgumentException("Discord message content must contain 1 to 2,000 characters.", nameof(content));
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, new Uri(_endpoint.AbsoluteUri + suffix));
            if (content is not null)
                request.Content = JsonContent.Create(new { content, allowed_mentions = new { parse = Array.Empty<string>() } });
            HttpResponseMessage response;
            try
            {
                response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                // Transport exceptions may contain the webhook credential in the request URI.
                throw new InvalidOperationException("Discord network request failed. A new post may have been accepted; check the channel before retrying.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new InvalidOperationException("Discord request timed out. A new post may have been accepted; check the channel before retrying.");
            }
            if (response.IsSuccessStatusCode) return response;
            if (response.StatusCode == HttpStatusCode.NotFound && method != HttpMethod.Post)
            {
                // Only Unknown Message (10008), not Unknown Webhook (10015), means a missing tracked post.
                using var error = await JsonDocument.ParseAsync(
                    await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (error.RootElement.TryGetProperty("code", out var code) && code.TryGetInt32(out var value) && value == 10008)
                    return response;
            }
            if ((int)response.StatusCode == 429 && attempt < 5)
            {
                double seconds;
                using (response)
                {
                    using var json = await JsonDocument.ParseAsync(
                        await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false),
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    if (!json.RootElement.TryGetProperty("retry_after", out var retry) ||
                        !retry.TryGetDouble(out seconds) || !double.IsFinite(seconds) || seconds < 0 || seconds > 60)
                        throw new InvalidOperationException("Discord returned an invalid or excessive rate-limit delay. Retry the scheduled task later.");
                }
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(seconds, 0.1)), cancellationToken).ConfigureAwait(false);
                continue;
            }
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new InvalidOperationException($"Discord returned HTTP {status}. Check the webhook and channel permissions. Run the task again after resolving the error.");
        }
    }

    [GeneratedRegex(@"\Ahttps://(?:discord\.com|discordapp\.com)/api/(?:v\d+/)?webhooks/\d+/[A-Za-z0-9_-]+\z")]
    private static partial Regex WebhookPattern();
}
