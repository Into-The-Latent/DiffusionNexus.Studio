using Xunit;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// The test classes that set <c>LoraSearchBox.Delay</c>, a static hook: they run one after the other, never in
/// parallel, so one class's held waits never reach another's search box.
/// </summary>
[CollectionDefinition(Name)]
public sealed class LoraSearchBoxCollection
{
    public const string Name = "LoraSearchBox.Delay";
}
