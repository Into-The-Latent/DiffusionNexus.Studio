namespace DiffusionNexus.Studio.Electron.Services;

/// <summary>
/// The generated THIRD-PARTY-NOTICES.txt, embedded at build time so the Licences page works offline
/// and always matches the binaries it ships with. The file itself is produced by
/// Scripts/Generate-ThirdPartyNotices.ps1 and verified fresh by CI; this class only reads it.
/// Copied from the installer.
/// </summary>
public static class ThirdPartyNotices
{
    public const string ResourceName = "THIRD-PARTY-NOTICES.txt";

    // Read once: the text sits in the Licences page's render tree, and every re-render would
    // otherwise re-read and re-decode the whole file on the circuit's sync context.
    private static readonly Lazy<string> Text = new(ReadResource, LazyThreadSafetyMode.ExecutionAndPublication);

    public static string Load() => Text.Value;

    private static string ReadResource()
    {
        using var stream = typeof(ThirdPartyNotices).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException(
                $"Embedded resource '{ResourceName}' is missing. Run Scripts/Generate-ThirdPartyNotices.ps1 and rebuild.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd();
    }
}
