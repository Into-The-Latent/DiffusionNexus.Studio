using DiffusionNexus.Studio.Electron.Services.Installs;
using Moq;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>A PC without any AI program, for what only asks whether there are some.</summary>
internal static class NoInstallations
{
    public static IInstallations It => Mock.Of<IInstallations>(i => i.Current == InstallationsState.Empty && i.LookAsync() == Task.CompletedTask);
}
