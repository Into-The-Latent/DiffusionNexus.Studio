namespace DiffusionNexus.Studio.Core.Content;

/// <summary>What the whole app shows. One mode for every module: there are no per-module overrides.</summary>
public enum ContentMode
{
    /// <summary>NSFW content is hidden everywhere, and every page says how much it hid.</summary>
    Sfw,

    Nsfw
}

/// <summary>The mode Studio starts in.</summary>
public enum StartMode
{
    Sfw,
    Nsfw,

    /// <summary>The mode it was closed in; SFW when there is none yet (a fresh install).</summary>
    AsLeft
}
