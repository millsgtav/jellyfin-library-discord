using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.DiscordInventory;

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        StateDirectory = Path.Combine(applicationPaths.DataPath, "discord-library-inventory");
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }
    public string StateDirectory { get; }
    public override string Name => "Discord Library Inventory";
    public override string Description => "Keeps an alphabetized inventory of movies and TV shows in Discord.";
    public override Guid Id => new("ed432f97-f513-4a18-bc41-dc8c7bb25ef8");

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new()
        {
            Name = Name,
            EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html"
        }
    ];
}
