namespace DiffusionNexus.Studio.Core.Settings;

/// <summary>
/// Which releases this install follows. Stable reads GitHub's latest full release; Preview also
/// takes pre-releases. Our words, never electron-updater's "latest" / "beta". Named for updates
/// but meant to drive the catalog channel too once Studio reads the catalog, as the installer's
/// one setting does.
/// </summary>
public enum UpdateChannel
{
    Stable,
    Preview,
}

/// <summary>Where the channel in effect came from.</summary>
public enum ChannelSource
{
    /// <summary>The saved setting (or Stable when there is none).</summary>
    Settings,

    /// <summary><see cref="UpdateChannelService.EnvironmentVariable"/>, which overrides the setting for the run.</summary>
    Environment,
}
