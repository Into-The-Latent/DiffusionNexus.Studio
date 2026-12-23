using System.Runtime.CompilerServices;
using DiffusionNexus.Studio.Core.Settings;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// These tests build the app's real container, with the real <see cref="StudioPaths"/>. Whatever a mistake may write there goes to a folder
/// of the test run, never to that of whoever runs the tests (#99): set before anything reads the paths.
/// </summary>
internal static class OwnDataFolder
{
    public static string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dn-studio-tests-{Guid.NewGuid():N}");

    [ModuleInitializer]
    internal static void Use() => Environment.SetEnvironmentVariable(StudioPaths.DataFolderVariable, Path);
}
