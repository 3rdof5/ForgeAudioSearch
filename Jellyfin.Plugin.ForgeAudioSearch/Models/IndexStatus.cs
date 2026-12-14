namespace Jellyfin.Plugin.ForgeAudioSearch.Models;

/// <summary>
/// Overall index state.
/// </summary>
public enum IndexStatus
{
    /// <summary>The index has not been initialized or scanned yet.</summary>
    NotInitialized,

    /// <summary>A full scan is in progress.</summary>
    Running,

    /// <summary>The last full scan finished successfully.</summary>
    Complete,

    /// <summary>The last full scan was interrupted or had per-item failures.</summary>
    Incomplete,

    /// <summary>The last full scan failed outright.</summary>
    Failed
}
