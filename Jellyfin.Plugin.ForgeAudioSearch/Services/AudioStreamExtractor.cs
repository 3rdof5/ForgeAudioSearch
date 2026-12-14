using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ForgeAudioSearch.Models;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Extracts audio stream metadata from Jellyfin's stored media metadata
/// (no FFmpeg, no probing — Jellyfin's stored metadata is authoritative, spec §5.2).
/// </summary>
public sealed class AudioStreamExtractor
{
    private readonly IMediaSourceManager _mediaSourceManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioStreamExtractor"/> class.
    /// </summary>
    /// <param name="mediaSourceManager">The media source manager.</param>
    public AudioStreamExtractor(IMediaSourceManager mediaSourceManager)
    {
        _mediaSourceManager = mediaSourceManager;
    }

    /// <summary>
    /// Extracts audio tracks for a movie or episode. Items of other types
    /// yield an empty result.
    /// </summary>
    /// <param name="item">The item to extract from.</param>
    /// <param name="indexedUtc">The indexing timestamp to stamp records with.</param>
    /// <returns>The item type and extracted audio track records.</returns>
    public (string ItemType, IReadOnlyList<AudioTrackRecord> Tracks) Extract(BaseItem item, DateTimeOffset indexedUtc)
    {
        var itemType = item switch
        {
            Movie => "Movie",
            Episode => "Episode",
            _ => null
        };

        if (itemType is null)
        {
            return (item.GetType().Name, Array.Empty<AudioTrackRecord>());
        }

        var mediaSources = _mediaSourceManager.GetStaticMediaSources(item, enablePathSubstitution: false, user: null);
        var tracks = new List<AudioTrackRecord>();

        foreach (var source in mediaSources)
        {
            var mediaSourceId = string.IsNullOrEmpty(source.Id) ? "0" : source.Id;

            foreach (var stream in source.MediaStreams)
            {
                if (stream.Type != MediaStreamType.Audio)
                {
                    continue;
                }

                var definition = CodecNormaliser.Normalise(stream.Codec, stream.Profile);
                var spatial = stream.AudioSpatialFormat switch
                {
                    AudioSpatialFormat.DolbyAtmos => "dolby-atmos",
                    AudioSpatialFormat.DTSX => "dts-x",
                    _ => null
                };

                tracks.Add(new AudioTrackRecord
                {
                    ItemId = item.Id,
                    ItemType = itemType,
                    MediaSourceId = mediaSourceId,
                    StreamIndex = stream.Index,
                    CodecRaw = stream.Codec ?? string.Empty,
                    CodecKey = definition.Key,
                    DisplayName = definition.DisplayName,
                    Language = string.IsNullOrWhiteSpace(stream.Language) ? null : stream.Language,
                    Channels = stream.Channels <= 0 ? null : stream.Channels,
                    ChannelLayout = string.IsNullOrWhiteSpace(stream.ChannelLayout) ? null : stream.ChannelLayout,
                    IsDefault = stream.IsDefault,
                    IsExternal = stream.IsExternal,
                    IsCommentary = null, // Not reliably supplied by Jellyfin metadata.
                    SpatialFormat = spatial,
                    LastIndexedUtc = indexedUtc
                });
            }
        }

        return (itemType, tracks);
    }
}
