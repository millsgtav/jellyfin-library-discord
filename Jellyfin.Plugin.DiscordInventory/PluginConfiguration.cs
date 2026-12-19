using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.DiscordInventory;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public string WebhookUrl { get; set; } = string.Empty;
}
