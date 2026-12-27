using DiffusionNexus.Studio.Core.Comparing;
using DiffusionNexus.Studio.Core.Content;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Electron.Services.Comparing;
using DiffusionNexus.Studio.Electron.Services.Datasets;
using DiffusionNexus.Studio.Electron.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;

namespace DiffusionNexus.Studio.Electron.Tests.Services.Comparing;

/// <summary>A comparer session on real folders in the temp folder (#113), and what it shows as short texts.</summary>
internal sealed class ComparerBench : IDisposable
{
    public ComparerBench(ContentMode mode = ContentMode.Nsfw)
    {
        Mode.Mode = mode;
        Settings.Settings = Files.StudioSettings();
        Datasets = new DatasetList(new DatasetReader(), Settings);
        Session = new ComparerSession(Datasets, Settings, Marks, Database, Mode, Log.For<ComparerSession>()) { RetryWait = (_, _) => Task.CompletedTask };
    }

    public DatasetFixture Files { get; } = new();

    public FakeStudioSettingsStore Settings { get; } = new();

    public FakeGalleryMarks Marks { get; } = new();

    public FakeStudioDatabase Database { get; } = new();

    public FakeContentModeService Mode { get; } = new();

    public TestLog Log { get; } = new();

    public DatasetList Datasets { get; }

    public ComparerSession Session { get; }

    public ComparerState State => Session.State;

    /// <summary>"img_1>img_1, img_2>img_2_upscaled": names without extensions.</summary>
    public string Pairs => Text(State.Pairs);

    public string Listed => Text(State.Listed);

    /// <summary>"Portraits V1/img_1 > Portraits V2/img_1"; "-" for a side without a picture.</summary>
    public string Stage => $"{On(State.ShownBefore)} > {On(State.ShownAfter)}";

    public string BeforeRow => Row(State.BeforePictures);

    public string AfterRow => Row(State.AfterPictures);

    /// <summary>Pictures "name" in "Portraits/V1", all of the same size and time.</summary>
    public ComparerBench Version(string dataset, int version, params string[] names)
    {
        foreach (var name in names) Files.Picture(Path.Combine(dataset, $"V{version}", name + ".png"));
        return this;
    }

    /// <summary>Pictures in a folder that is no dataset. The folder's path.</summary>
    public string Folder(string folder, params string[] names)
    {
        var path = Path.Combine(Files.Other, folder);
        Directory.CreateDirectory(path);
        foreach (var name in names) Picture(Path.Combine(path, name + ".png"));
        return path;
    }

    public static string Picture(string path)
    {
        File.WriteAllBytes(path, DatasetFixture.Encode(4, 4, SkiaSharp.SKColors.Teal, SkiaSharp.SKEncodedImageFormat.Png));
        return path;
    }

    public static DatasetMedia Media(string path) => ComparerFolder.ReadPaths([path]).Pictures.Single();

    public static string Text(IEnumerable<ComparerPair> pairs) => string.Join(", ", pairs.Select(p => $"{Name(p.Before)}>{Name(p.After)}"));

    private static string Row(IEnumerable<ComparerPicture> pictures) => string.Join(", ", pictures.Select(p => Name(p) + (p.IsUnpaired ? "?" : "")));

    private static string Name(ComparerPicture picture) => Path.GetFileNameWithoutExtension(picture.Media.Name);

    private static string On(ComparerPicture? picture) => picture is null ? "-" : $"{picture.Place}/{Name(picture)}";

    public void Dispose()
    {
        Session.Dispose();
        Files.Dispose();
    }
}
