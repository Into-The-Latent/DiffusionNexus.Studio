# DiffusionNexus Studio — Project Context

The Electron.NET + Blazor rebuild of DiffusionNexus. It runs alongside the old Avalonia app
(`Little-God1983/DiffusionNexus`) while features are rebuilt. Design documents:
`docs/superpowers/specs/`, plans: `docs/superpowers/plans/`.

## Build, test, layout

```powershell
dotnet build DiffusionNexus.Studio.slnx
dotnet test  DiffusionNexus.Studio.slnx --no-build
dotnet run --project src/DiffusionNexus.Studio.Electron    # opens the Electron window itself
```

| Project | Role |
|---|---|
| `src/DiffusionNexus.Studio.Core` | Framework-free: settings, the update channel |
| `src/DiffusionNexus.Studio.Electron` | Electron.NET + Blazor Server host, updater, pages |
| `tests/DiffusionNexus.Studio.Core.Tests` | xUnit |
| `tests/DiffusionNexus.Studio.Electron.Tests` | xUnit + bunit |

- .NET SDK pinned in `global.json` (10.0.404). All projects `net10.0`, Nullable + ImplicitUsings.
- Test packages: xUnit 2.9.3, Moq 4.20.72, bunit 2.8.6, FluentAssertions **7.2.2 (never 8.x: commercial licence)**.
- After every change: build with 0 warnings, then run the tests.
- `dotnet run` starts Electron and opens a window: move it to the BenQ monitor before looking at it.

## Rules that must not be broken

- `ElectronPackageId` (`diffusion-nexus-studio`) is the NSIS appId. It never changes after the first
  release, or every installed copy loses its update path.
- There is no version in the repository (`0.0.0-dev` locally). Releases pass `-p:Version=X.Y.Z`,
  always plain, never a suffix.
