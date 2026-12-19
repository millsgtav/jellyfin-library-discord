using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.DiscordInventory;

public sealed class InventoryTask(InventoryService service) : IScheduledTask
{
    public string Name => "Post Discord library inventory";
    public string Key => "DiscordLibraryInventory";
    public string Description => "Refreshes movie and TV series titles in Discord; excludes episodes and removes surplus inventory posts.";
    public string Category => "Library";

    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken) =>
        service.PublishAsync(progress, cancellationToken);

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new()
        {
            Type = TaskTriggerInfoType.WeeklyTrigger,
            DayOfWeek = DayOfWeek.Sunday,
            TimeOfDayTicks = TimeSpan.FromHours(9).Ticks
        }
    ];
}
