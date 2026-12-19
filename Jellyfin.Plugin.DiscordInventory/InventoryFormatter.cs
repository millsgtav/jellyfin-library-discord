using System.Text;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.DiscordInventory;

public enum InventoryKind { Movie, Series }
public sealed record InventoryEntry(InventoryKind Kind, string Name, int? Year);

public static partial class InventoryFormatter
{
    public static IReadOnlyList<string> Format(IEnumerable<InventoryEntry> entries, DateTimeOffset updated)
    {
        var items = entries.Select(entry => entry with { Name = Whitespace().Replace(entry.Name, " ").Trim() })
            .Where(entry => entry.Name.Length > 0)
            .ToArray();
        var movies = Titles(items, InventoryKind.Movie);
        var series = Titles(items, InventoryKind.Series);
        var lines = new List<string> { "**Movies**" };
        lines.AddRange(movies.Length == 0 ? ["(none)"] : movies);
        lines.Add(string.Empty);
        lines.Add("**TV shows**");
        lines.AddRange(series.Length == 0 ? ["(none)"] : series);

        // Reserve room for the repeated timestamp, counts and part number.
        const int bodyLimit = 1800;
        var bodies = new List<string>();
        var body = new StringBuilder();
        foreach (var line in lines)
        {
            var remaining = line;
            while (remaining.Length > bodyLimit)
            {
                Flush();
                var length = bodyLimit;
                if (char.IsHighSurrogate(remaining[length - 1])) length--;
                bodies.Add(remaining[..length]);
                remaining = remaining[length..];
            }
            if (body.Length + remaining.Length + 1 > bodyLimit) Flush();
            body.Append(remaining).Append('\n');
        }
        Flush();

        return bodies.Select((text, index) =>
            $"**Jellyfin library** | {updated.UtcDateTime:yyyy-MM-dd HH:mm} UTC\n" +
            $"Movies: {movies.Length} | TV shows: {series.Length} | Part {index + 1}/{bodies.Count}\n\n{text}")
            .ToArray();

        void Flush()
        {
            if (body.Length == 0) return;
            bodies.Add(body.ToString().TrimEnd('\n'));
            body.Clear();
        }
    }

    private static string[] Titles(InventoryEntry[] entries, InventoryKind kind) =>
        entries.Where(entry => entry.Kind == kind)
            .Select(entry => entry.Year.HasValue ? $"{entry.Name} ({entry.Year})" : entry.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.InvariantCultureIgnoreCase)
            .Select(title => Markdown().Replace(title, @"\$1"))
            .ToArray();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
    [GeneratedRegex(@"([\\`*_~|>\[\]])")]
    private static partial Regex Markdown();
}
