using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// The test classes that set <c>AppSearchBox.Delay</c>, a static hook: they run one after the other, never in
/// parallel, so one class's held waits never reach another's search box.
/// </summary>
[CollectionDefinition(Name)]
public sealed class SearchDelayCollection
{
    public const string Name = "AppSearchBox.Delay";
}
