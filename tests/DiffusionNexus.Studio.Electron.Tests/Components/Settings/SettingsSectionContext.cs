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
/// reverses the text, and the check is a fake that answers what the test sets.
/// </summary>
public abstract class SettingsSectionContext : BunitContext
{
    internal FakeStudioSettingsStore Settings { get; } = new();

    internal FakeDesktopShell Shell { get; } = new();

    internal LoraFolderChanges FolderChanges { get; } = new();

    internal FakeApiKeyCheck Check { get; } = new();

    internal ApiKeys Keys { get; }

    /// <summary>The protector <see cref="Keys"/> uses; a test makes it fail to read.</summary>
    internal ReversingProtector Protector { get; } = new();

    /// <summary>A folder that is there; <see cref="Missing"/> is one that is not.</summary>
    protected string Existing { get; }

    protected string Missing { get; }

    private readonly string _temp = Path.Combine(Path.GetTempPath(), $"dn-studio-settings-ui-{Guid.NewGuid():N}");

    protected SettingsSectionContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Existing = Directory.CreateDirectory(Path.Combine(_temp, "Loras")).FullName;
        Missing = Path.Combine(_temp, "Gone");
        Keys = new ApiKeys(Settings, Protector);

        Services.AddSingleton<IStudioSettingsStore>(Settings);
        Services.AddSingleton<IDesktopShell>(Shell);
        Services.AddSingleton(FolderChanges);
        Services.AddSingleton<IApiKeys>(Keys);
        Services.AddSingleton<IApiKeyCheck>(Check);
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

        public string Protect(string plain) => new([.. plain.Reverse()]);

        public string? Unprotect(string protectedText) => Unreadable ? null : new string([.. protectedText.Reverse()]);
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
