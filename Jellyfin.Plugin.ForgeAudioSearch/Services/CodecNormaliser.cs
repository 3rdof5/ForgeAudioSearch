using Jellyfin.Plugin.ForgeAudioSearch.Models;

namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Normalizes raw codec identifiers (and profiles) reported by Jellyfin into
/// stable keys and display labels (spec §5.3).
/// </summary>
/// <remarks>
/// The mapping is intentionally conservative: distinct codecs are not collapsed
/// unless the distinction is reliable. Unknown identifiers are retained as the
/// "unknown" key (never offered as a normal filter choice in the UI).
/// DTS:X is not exposed as a separate key because Jellyfin/FFmpeg metadata
/// cannot reliably distinguish it from the underlying DTS codec/profile.
/// </remarks>
public static class CodecNormaliser
{
    /// <summary>Normalized key for items whose codec cannot be identified.</summary>
    public const string UnknownKey = "unknown";

    private static readonly Dictionary<string, string> DisplayNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["truehd"] = "Dolby TrueHD",
        ["eac3"] = "Dolby Digital Plus (E-AC-3)",
        ["ac3"] = "Dolby Digital (AC-3)",
        ["dts"] = "DTS",
        ["dts-hd-ma"] = "DTS-HD Master Audio",
        ["dts-hd-hra"] = "DTS-HD High Resolution Audio",
        ["aac"] = "AAC",
        ["mp3"] = "MP3",
        ["mp2"] = "MP2 (MPEG Audio Layer II)",
        ["wmapro"] = "WMA Pro",
        ["wma"] = "WMA",
        ["flac"] = "FLAC",
        ["opus"] = "Opus",
        ["vorbis"] = "Vorbis",
        ["pcm"] = "PCM",
        [UnknownKey] = "Unknown Codec"
    };

    /// <summary>
    /// Normalizes a raw codec identifier (plus optional profile string) into
    /// a stable codec definition.
    /// </summary>
    /// <param name="codecRaw">The raw codec identifier, e.g. "dts".</param>
    /// <param name="profile">The stream profile string, e.g. "MA / Core".</param>
    /// <returns>The normalized codec definition (never null).</returns>
    public static CodecDefinition Normalise(string? codecRaw, string? profile)
    {
        var raw = (codecRaw ?? string.Empty).Trim().ToLowerInvariant();
        var prof = (profile ?? string.Empty).ToLowerInvariant();

        switch (raw)
        {
            case "truehd":
                return Define("truehd");

            case "eac3":
                return Define("eac3");

            case "ac3":
                return Define("ac3");

            case "dts":
            case "dca":
                // DTS core, DTS-HD HRA, DTS-HD MA differ by profile. DTS:X is
                // carried by DTS-HD MA or DTS core, so profile-based keys win.
                if (prof.Contains("ma"))
                {
                    return Define("dts-hd-ma");
                }

                if (prof.Contains("hra") || prof.Contains("hi res"))
                {
                    return Define("dts-hd-hra");
                }

                return Define("dts");

            case "aac":
            case "aac_lc":
            case "aac-lc":
            case "aac_latm":
                return Define("aac");

            case "mp3":
                return Define("mp3");

            case "mp2":
                return Define("mp2");

            case "wmapro":
                return Define("wmapro");

            case "wmav1":
            case "wmav2":
                return Define("wma");

            case "flac":
                return Define("flac");

            case "opus":
                return Define("opus");

            case "vorbis":
                return Define("vorbis");

            default:
                if (raw.StartsWith("pcm", StringComparison.Ordinal))
                {
                    return Define("pcm");
                }

                return Define(UnknownKey);
        }
    }

    private static CodecDefinition Define(string key)
    {
        return new CodecDefinition(key, DisplayNames[key]);
    }
}
