using Bunit;
using DiffusionNexus.Studio.Core.Settings;
using DiffusionNexus.Studio.Electron.Services;
using DiffusionNexus.Studio.Electron.Services.Accounts;
using DiffusionNexus.Studio.Electron.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace DiffusionNexus.Studio.Electron.Tests.Components.Settings;

/// <summary>
/// The Settings sections of #42 over the fake settings file, the fake desktop and real folders in the temp folder (whether a
/// folder is reachable is asked of the disk). The keys go through the real <see cref="ApiKeys"/> with a protector that
/// reverses the text, and the check is a fake that answers what the test sets. The import is a fake the test drives, and the
/// look at the folders goes to the disk unless a test holds it.
/// </summary>
public abstract class SettingsSectionContext : BunitContext
{
    internal FakeStudioSettingsStore Settings { get; } = new();

    internal FakeDesktopShell Shell { get; } = new();

    internal LoraFolderChanges FolderChanges { get; } = new();

    internal ModelFolderChanges ModelFolderChanges { get; } = new();

    internal GalleryFolderChanges GalleryFolderChanges { get; } = new();

    internal FakeApiKeyCheck Check { get; } = new();

    internal ApiKeys Keys { get; }

    /// <summary>The protector <see cref="Keys"/> uses; a test makes it fail to read.</summary>
    internal ReversingProtector Protector { get; } = new();

    internal FakeLegacyImportService Import { get; } = new();

    internal HeldReachability Reachability { get; } = new();

    /// <summary>A folder that is there; <see cref="Missing"/> is one that is not.</summary>
    protected string Existing { get; }

    protected string Missing { get; }

    private readonly string _temp = Path.Combine(Path.GetTempPath(), $"dn-studio-settings-ui-{Guid.NewGuid():N}");

    protected SettingsSectionContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Existing = Directory.CreateDirectory(Path.Combine(_temp, "Loras")).FullName;
        Missing = Path.Combine(_temp, "Gone");
        Keys = new ApiKeys(Settings, Protector, new DiffusionNexus.Studio.Core.Logging.LogSecrets());

        Services.AddSingleton<IStudioSettingsStore>(Settings);
        Services.AddSingleton<IDesktopShell>(Shell);
        Services.AddSingleton(FolderChanges);
        Services.AddSingleton(ModelFolderChanges);
        Services.AddSingleton(GalleryFolderChanges);
        Services.AddSingleton<IApiKeys>(Keys);
        Services.AddSingleton<IApiKeyCheck>(Check);
        Services.AddSingleton<DiffusionNexus.Studio.Data.Legacy.ILegacyImportService>(Import);
        Services.AddSingleton<IFolderReachability>(Reachability);
        Services.AddScoped<WindowFocus>();
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    /// <summary>Finds an element and uses it in one go on the renderer's dispatcher, as the dataset tests do.</summary>
    protected static void Do<T>(IRenderedComponent<T> cut, Action act) where T : IComponent => cut.InvokeAsync(act).GetAwaiter().GetResult();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
        }
    }

    internal sealed class ReversingProtector : IKeyProtector
    {
        public bool Unreadable { get; set; }

        /// <summary>When set, Protect throws as DPAPI does when Windows cannot protect the key.</summary>
        public bool CannotProtect { get; set; }

        public string Protect(string plain) =>
            CannotProtect ? throw new System.Security.Cryptography.CryptographicException("The fixture cannot protect it.") : new([.. plain.Reverse()]);

        public string? Unprotect(string protectedText) => Unreadable ? null : new string([.. protectedText.Reverse()]);
    }

    /// <summary>The disk's answer, held while <see cref="Gate"/> is set and not completed; counts the looks.</summary>
    internal sealed class HeldReachability : IFolderReachability
    {
        private readonly FolderReachability _disk = new();

        public TaskCompletionSource? Gate { get; set; }

        public int Looks { get; private set; }

        /// <summary>Folders on a drive that is away, whatever this PC's drives are: not reachable, and never gone.</summary>
        public HashSet<string> Away { get; } = [];

        public async Task<IReadOnlySet<string>> FindUnreachableAsync(IReadOnlyList<string> paths)
        {
            Looks++;
            if (Gate is { } gate) await gate.Task;
            var unreachable = await _disk.FindUnreachableAsync(paths);
            return paths.Where(p => Away.Contains(p) || unreachable.Contains(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        // Asked together with the look above: not a second look.
        public async Task<IReadOnlySet<string>> FindGoneAsync(IReadOnlyList<string> paths)
        {
            if (Gate is { } gate) await gate.Task;
            return await _disk.FindGoneAsync([.. paths.Where(p => !Away.Contains(p))]);
        }
    }

    /// <summary>Answers <see cref="Answer"/>; while <see cref="Gate"/> is set, only once it is completed.</summary>
    internal sealed class FakeApiKeyCheck : IApiKeyCheck
    {
        public KeyCheck Answer { get; set; } = new(KeyVerdict.Works, "Works");

        public TaskCompletionSource? Gate { get; set; }

        public List<(ApiKeyKind Kind, string Key)> Checked { get; } = [];

        public async Task<KeyCheck> CheckAsync(ApiKeyKind kind, string plain, CancellationToken ct = default)
        {
            Checked.Add((kind, plain));
            if (Gate is { } gate) await gate.Task.WaitAsync(ct);
            return Answer;
        }
    }
}
