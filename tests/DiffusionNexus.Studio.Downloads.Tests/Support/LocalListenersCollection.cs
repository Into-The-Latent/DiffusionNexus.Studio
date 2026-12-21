using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Support;

/// <summary>
/// The tests that start local <see cref="System.Net.HttpListener"/>s on free ports run one after the other: two classes in
/// parallel could be handed the same free port between the probe and the start (a flake seen once in review round 4 of #46).
/// </summary>
[CollectionDefinition(Name)]
public sealed class LocalListenersCollection
{
    public const string Name = "Local HTTP listeners";
}
