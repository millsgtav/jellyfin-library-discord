using Xunit;

namespace Jellyfin.Plugin.DiscordInventory.Tests;

public sealed class InventoryFormatterTests
{
    private static readonly DateTimeOffset Updated = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SortsDeduplicatesAndKeepsRemakesAndCategories()
    {
        var messages = InventoryFormatter.Format(
        [
            new(InventoryKind.Movie, "Zulu", 2000),
            new(InventoryKind.Movie, " Alpha\n Film ", 1990),
            new(InventoryKind.Movie, "alpha film", 1990),
            new(InventoryKind.Movie, "Alpha Film", 2020),
            new(InventoryKind.Series, "Alpha Film", 2020)
        ], Updated);
        var text = Assert.Single(messages);
        Assert.Contains("Movies: 3 | TV shows: 1", text);
        Assert.Contains("Alpha Film (1990)\nAlpha Film (2020)\nZulu (2000)", text);
        Assert.Contains("**TV shows**\nAlpha Film (2020)", text);
    }

    [Fact]
    public void LargeLibraryHasEveryTitleAndObeysExactLimit()
    {
        var entries = Enumerable.Range(0, 5000)
            .Select(index => new InventoryEntry(InventoryKind.Movie, $"Film {index:D5}", 2000)).ToArray();
        var messages = InventoryFormatter.Format(entries, Updated);
        Assert.True(messages.Count > 1);
        Assert.All(messages, message => Assert.InRange(message.Length, 1, 2000));
        var text = string.Join("\n", messages);
        foreach (var entry in entries) Assert.Contains($"{entry.Name} (2000)", text);
        Assert.Contains($"Part {messages.Count}/{messages.Count}", messages[^1]);
    }

    [Fact]
    public void VeryLongUnicodeTitleIsNotTruncatedOrSplitInsideSurrogate()
    {
        var title = string.Concat(Enumerable.Repeat(char.ConvertFromUtf32(0x1F3AC), 3000));
        var messages = InventoryFormatter.Format([new(InventoryKind.Movie, title, null)], Updated);
        Assert.All(messages, message =>
        {
            Assert.InRange(message.Length, 1, 2000);
            for (var index = 0; index < message.Length; index++)
            {
                if (char.IsHighSurrogate(message[index]))
                    Assert.True(index + 1 < message.Length && char.IsLowSurrogate(message[++index]));
                else Assert.False(char.IsLowSurrogate(message[index]));
            }
        });
        Assert.Equal(3000, messages.Sum(message => message.Count(character => character == '\uD83C')));
    }

    [Fact]
    public void EmptyLibraryProducesExplicitInventoryAndEscapesMarkdown()
    {
        var empty = Assert.Single(InventoryFormatter.Format([], Updated));
        Assert.Contains("Movies: 0 | TV shows: 0", empty);
        Assert.Contains("**Movies**\n(none)", empty);
        var text = Assert.Single(InventoryFormatter.Format([new(InventoryKind.Series, "*Show* [HD]", null)], Updated));
        Assert.Contains(@"\*Show\* \[HD\]", text);
    }
}
