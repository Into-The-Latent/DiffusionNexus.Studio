# Package inventory

Every package DiffusionNexus Studio uses, with its licence. GENERATED FILE - DO NOT EDIT BY HAND.
Regenerate with `pwsh Scripts/Generate-ThirdPartyNotices.ps1`; rules in `docs/third-party-licenses.md`.

- **Source**: `nuget` (restore graph of a project), `npm` (bundled into app.asar), `bundled` (part of the
  installed app), `setup.exe` (inside the setup program), `build` (used to build, not shipped).
- **Ships**: in what users install. For NuGet: in the restore closure of the shipped project, a superset.
- **Status**: `allowed` (on the allow-list) or `exception` (accepted by the owner, with the reason).

| Package | Version | Licence | Source | Used by | Ships | Status |
|---|---|---|---|---|---|---|
| AngleSharp | 1.10.1 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| AngleSharp.Css | 1.4.1 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| AngleSharp.Diffing | 1.1.1 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| bunit | 2.15.2 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Castle.Core | 5.2.1 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | nuget | DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| ElectronNET.Core | 0.7.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| ElectronNET.Core.API | 0.7.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| ElectronNET.Core.AspNet | 0.7.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| FluentAssertions | 7.2.2 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Humanizer.Core | 2.14.1 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.AspNetCore.Authorization | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Components | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Components.Analyzers | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Components.Authorization | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Components.Forms | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Components.Web | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Components.WebAssembly | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Components.WebAssembly.Authentication | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.AspNetCore.Metadata | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.Build.Framework | 18.0.2 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.CodeAnalysis.Analyzers | 3.11.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.CodeAnalysis.Common | 5.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.CodeAnalysis.CSharp | 5.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.CodeAnalysis.CSharp.Workspaces | 5.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.CodeAnalysis.Workspaces.Common | 5.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.CodeAnalysis.Workspaces.MSBuild | 5.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.CodeCoverage | 18.13.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Data.Sqlite.Core | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.EntityFrameworkCore | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.EntityFrameworkCore.Abstractions | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.EntityFrameworkCore.Analyzers | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.EntityFrameworkCore.Design | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.EntityFrameworkCore.Relational | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.EntityFrameworkCore.Sqlite | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.EntityFrameworkCore.Sqlite.Core | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.Extensions.Caching.Abstractions | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Caching.Memory | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Configuration | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Configuration.Abstractions | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Configuration.Binder | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Configuration.FileExtensions | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.Extensions.Configuration.Json | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.Extensions.DependencyInjection | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Civitai, DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.DependencyModel | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Microsoft.Extensions.Diagnostics | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Diagnostics.Abstractions | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.FileProviders.Abstractions | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.Extensions.FileProviders.Physical | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.Extensions.FileSystemGlobbing | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.Extensions.Http | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Localization.Abstractions | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.Extensions.Logging | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Logging.Abstractions | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Civitai, DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Options | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Options.ConfigurationExtensions | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Primitives | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Extensions.Validation | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.JSInterop | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.JSInterop.WebAssembly | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Electron.Tests | no | allowed |
| Microsoft.ML.OnnxRuntime | 1.32.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| Microsoft.ML.OnnxRuntime.Managed | 1.32.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| Microsoft.NET.Test.Sdk | 18.13.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.TestPlatform.ObjectModel | 18.13.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.TestPlatform.TestHost | 18.13.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.VisualStudio.SolutionPersistence | 1.0.52 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Microsoft.Win32.SystemEvents | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Microsoft.Win32.SystemEvents | 8.0.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| Mono.TextTemplating | 3.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Moq | 4.21.0 | BSD-3-Clause | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| Newtonsoft.Json | 13.0.4 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| Serilog | 4.4.0 | Apache-2.0 | nuget | DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| Serilog.Sinks.File | 7.0.0 | Apache-2.0 | nuget | DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| SkiaSharp | 4.159.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| SkiaSharp.NativeAssets.macOS | 4.159.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| SkiaSharp.NativeAssets.Win32 | 4.159.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| SocketIO.Core | 3.1.2 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| SocketIO.Serializer.Core | 3.1.2 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| SocketIO.Serializer.SystemTextJson | 3.1.2 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| SocketIOClient | 3.1.2 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| SQLitePCLRaw.bundle_e_sqlite3 | 2.1.14 | Apache-2.0 | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| SQLitePCLRaw.core | 2.1.14 | Apache-2.0 | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| SQLitePCLRaw.lib.e_sqlite3 | 2.1.14 | Apache-2.0 | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| SQLitePCLRaw.provider.e_sqlite3 | 2.1.14 | Apache-2.0 | nuget | DiffusionNexus.Studio.Data, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| System.CodeDom | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| System.CodeDom | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| System.Composition | 9.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| System.Composition.AttributedModel | 9.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| System.Composition.Convention | 9.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| System.Composition.Hosting | 9.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| System.Composition.Runtime | 9.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| System.Composition.TypedParts | 9.0.0 | MIT | nuget | DiffusionNexus.Studio.Data | no | allowed |
| System.Configuration.ConfigurationManager | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| System.Diagnostics.EventLog | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| System.Drawing.Common | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| System.Drawing.Common | 8.0.22 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| System.Management | 10.0.13 | MIT | nuget | DiffusionNexus.Studio.Downloads, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine, DiffusionNexus.Studio.Engine.Tests | yes | allowed |
| System.Numerics.Tensors | 9.0.0 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| System.Security.Cryptography.ProtectedData | 10.0.16 | MIT | nuget | DiffusionNexus.Studio.Electron, DiffusionNexus.Studio.Electron.Tests | yes | allowed |
| System.Security.Cryptography.ProtectedData | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| System.Security.Permissions | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| System.Windows.Extensions | 6.0.0 | MIT | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit | 2.9.3 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit.abstractions | 2.0.3 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit.analyzers | 1.18.0 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit.assert | 2.9.3 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit.core | 2.9.3 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit.extensibility.core | 2.9.3 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit.extensibility.execution | 2.9.3 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| xunit.runner.visualstudio | 4.0.2 | Apache-2.0 | nuget | DiffusionNexus.Studio.Civitai.Tests, DiffusionNexus.Studio.Core.Tests, DiffusionNexus.Studio.Data.Tests, DiffusionNexus.Studio.Downloads.Tests, DiffusionNexus.Studio.Electron.Tests, DiffusionNexus.Studio.Engine.Tests | no | allowed |
| @socket.io/component-emitter | 3.1.2 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| @types/cors | 2.8.19 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| @types/node | 22.20.7 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| @types/ws | 8.18.2 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| accepts | 1.3.8 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| argparse | 2.0.1 | Python-2.0 | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| builder-util-runtime | 9.7.0 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| cookie | 0.7.2 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| cors | 2.8.6 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| dasherize | 2.0.0 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| debug | 4.4.3 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| electron-updater | 6.8.11 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| engine.io | 6.6.13 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| engine.io-parser | 5.2.3 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| fs-extra | 10.1.0 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| graceful-fs | 4.2.12 | BlueOak-1.0.0 | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| image-size | 1.2.1 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| inherits | 2.0.4 | ISC | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| js-yaml | 4.3.3 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| jsonfile | 6.2.1 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| lazy-val | 1.0.5 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| lodash.escaperegexp | 4.1.2 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| lodash.isequal | 4.5.0 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| mime-db | 1.52.0 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| mime-types | 2.1.35 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| ms | 2.1.3 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| negotiator | 0.6.3 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| object-assign | 4.1.1 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| queue | 6.0.2 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| sax | 1.6.1 | BlueOak-1.0.0 | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| semver | 7.7.4 | ISC | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| socket.io | 4.8.4 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| socket.io-adapter | 2.5.9 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| socket.io-parser | 4.2.7 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| tiny-typed-emitter | 2.1.0 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| undici-types | 6.21.0 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| universalify | 2.0.1 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| vary | 1.1.2 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| ws | 8.23.1 | MIT | npm | DiffusionNexus.Studio.Electron (app.asar) | yes | allowed |
| .NET 10 runtime, ASP.NET Core shared framework and base class libraries | 10 | MIT | bundled | the installed app | yes | allowed |
| Chromium and Node.js components in Electron | * | various (see LICENSES.chromium.html) | bundled | the installed app | yes | exception: Shipped inside the Electron runtime; electron-builder installs their complete notices beside the exe. |
| Eigen, named in the notices of Microsoft.ML.OnnxRuntime | * | MPL-2.0 | bundled | the installed app | yes | exception: Bundled by Microsoft in its ONNX Runtime package, used unchanged for the Gallery's "Check my pictures"; its notices are shipped. |
| Electron | 44.10.0 | MIT | bundled | the installed app | yes | allowed |
| 7-Zip nsis7z plugin | * | LGPL-2.1-only | setup.exe | the setup program | yes | exception: Unpacks the app inside the setup.exe; an unmodified separate plugin of electron-builder's NSIS resources, licence text shipped. |
| NSIS | 3.0.4.1 | Zlib | setup.exe | the setup program | yes | allowed |
| .NET SDK | 10.0.405 | MIT | build | the build | no | allowed |
| electron-builder | 26.0 | MIT | build | the build | no | allowed |
