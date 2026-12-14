namespace Jellyfin.Plugin.ForgeAudioSearch.Models;

/// <summary>
/// A normalized codec: stable key plus human-readable label.
/// </summary>
/// <param name="Key">Stable lowercase key used for filtering.</param>
/// <param name="DisplayName">Human-readable label.</param>
public sealed record CodecDefinition(string Key, string DisplayName);
