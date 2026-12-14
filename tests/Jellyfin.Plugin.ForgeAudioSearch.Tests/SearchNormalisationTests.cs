using Jellyfin.Plugin.ForgeAudioSearch.Services;
using Xunit;

namespace Jellyfin.Plugin.ForgeAudioSearch.Tests;

/// <summary>
/// Tests for punctuation-insensitive title matching (e.g. "spiderman" must
/// match "Spider-Man: No Way Home").
/// </summary>
public class SearchNormalisationTests
{
    [Theory]
    [InlineData("Spider-Man: No Way Home", "spiderman", true)]
    [InlineData("Spider-Man: No Way Home", "spider-man", true)]
    [InlineData("Spider-Man: No Way Home", "spider man", true)]
    [InlineData("Spider-Man: No Way Home", "no way home", true)]
    [InlineData("(500) Days of Summer", "500 days", true)]
    [InlineData("(500) Days of Summer", "500daysofsummer", true)]
    [InlineData("Zombieland", "zomb", true)]
    [InlineData("Zombieland", "zombie", true)] // substring: "zombie" is in "zombieland"
    [InlineData("1917", "191", true)]
    [InlineData("1917", "1917", true)]
    public void NormalizedMatching_BridgesPunctuation(string itemName, string query, bool shouldMatch)
    {
        var normalizedItem = SearchService.NormalizeForSearch(itemName);
        var normalizedQuery = SearchService.NormalizeForSearch(query);

        Assert.Equal(shouldMatch, normalizedItem.Contains(normalizedQuery, StringComparison.Ordinal));
    }

    [Fact]
    public void NormalizeForSearch_HandlesNullAndEmpty()
    {
        Assert.Equal(string.Empty, SearchService.NormalizeForSearch(null));
        Assert.Equal(string.Empty, SearchService.NormalizeForSearch(""));
        Assert.Equal(string.Empty, SearchService.NormalizeForSearch("  -–—' "));
    }
}
