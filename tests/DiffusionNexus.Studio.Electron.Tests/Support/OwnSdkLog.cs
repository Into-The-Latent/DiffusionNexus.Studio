using System.Runtime.CompilerServices;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Studio.Electron.Services.Console;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>
/// The SDK's classes take their logger once, when the first of them is used. The app opens it before that; here any test may be the first one to use the SDK,
/// so it is opened before all of them. Until a test listens (<see cref="SdkLog.Listen"/>) the lines go nowhere.
/// </summary>
internal static class OwnSdkLog
{
    [ModuleInitializer]
    internal static void Open()
    {
        SdkLog.Open();

        // It takes its logger now: one test closes the log for a moment.
        RuntimeHelpers.RunClassConstructor(typeof(FileInstallHistory).TypeHandle);
    }
}
