using Jellyfin.Plugin.ForgeAudioSearch.Services;
using Xunit;

namespace Jellyfin.Plugin.ForgeAudioSearch.Tests;

/// <summary>
/// Tests for codec normalization (spec §5.3 alias table).
/// </summary>
public class CodecNormaliserTests
{
    [Theory]
    [InlineData("truehd", null, "truehd", "Dolby TrueHD")]
    [InlineData("eac3", null, "eac3", "Dolby Digital Plus (E-AC-3)")]
    [InlineData("ac3", null, "ac3", "Dolby Digital (AC-3)")]
    [InlineData("dts", null, "dts", "DTS")]
    [InlineData("dts", "Core", "dts", "DTS")]
    [InlineData("dts", "MA / Core", "dts-hd-ma", "DTS-HD Master Audio")]
    [InlineData("dts", "X / MA / Core", "dts-hd-ma", "DTS-HD Master Audio")]
    [InlineData("dts", "HRA / Core", "dts-hd-hra", "DTS-HD High Resolution Audio")]
    [InlineData("dts", "X / Core", "dts", "DTS")] // DTS:X is not exposed as a separate key (spec §5.3)
    [InlineData("dca", "MA / Core", "dts-hd-ma", "DTS-HD Master Audio")]
    [InlineData("aac", null, "aac", "AAC")]
    [InlineData("aac_lc", null, "aac", "AAC")]
    [InlineData("aac_latm", null, "aac", "AAC")]
    [InlineData("mp3", null, "mp3", "MP3")]
    [InlineData("mp2", null, "mp2", "MP2 (MPEG Audio Layer II)")]
    [InlineData("wmapro", null, "wmapro", "WMA Pro")]
    [InlineData("wmav2", null, "wma", "WMA")]
    [InlineData("wmav1", null, "wma", "WMA")]
    [InlineData("flac", null, "flac", "FLAC")]
    [InlineData("opus", null, "opus", "Opus")]
    [InlineData("vorbis", null, "vorbis", "Vorbis")]
    [InlineData("pcm", null, "pcm", "PCM")]
    [InlineData("pcm_s16le", null, "pcm", "PCM")]
    [InlineData("pcm_bluray", null, "pcm", "PCM")]
    [InlineData("exoticcode", null, "unknown", "Unknown Codec")]
    [InlineData(null, null, "unknown", "Unknown Codec")]
    [InlineData("", null, "unknown", "Unknown Codec")]
    [InlineData("TRUEHD", null, "truehd", "Dolby TrueHD")] // case-insensitive
    public void Normalise_MapsKnownCodecs(string? raw, string? profile, string expectedKey, string expectedDisplayName)
    {
        var result = CodecNormaliser.Normalise(raw, profile);

        Assert.Equal(expectedKey, result.Key);
        Assert.Equal(expectedDisplayName, result.DisplayName);
    }
}
