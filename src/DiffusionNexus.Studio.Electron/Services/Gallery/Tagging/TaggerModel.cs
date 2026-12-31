using DiffusionNexus.Studio.Downloads;

namespace DiffusionNexus.Studio.Electron.Services.Gallery.Tagging;

/// <summary>One file the tagger needs, as it is on Hugging Face.</summary>
/// <param name="Name">Its name in Studio's folder.</param>
/// <param name="Detail">What the downloads panel calls it.</param>
internal sealed record TaggerFile(string Remote, string Name, string Detail, long Size, string Sha256)
{
    public string Key => $"studio-tool:{TaggerModel.Repository}@{TaggerModel.Revision}:{Remote}";

    public DownloadRequest Request(string folder) => new()
    {
        Key = Key,
        Title = "Picture tagger",
        Detail = Detail,
        Kind = DownloadKind.StudioTool,
        Url = $"https://huggingface.co/{TaggerModel.Repository}/resolve/{TaggerModel.Revision}/{Remote}",
        FileName = Name,
        TargetDirectory = folder,
        SizeBytes = Size,
        Sha256 = Sha256,
        AskedBy = "Picture tagger",
    };
}

/// <summary>
/// The model behind "Check my pictures" (#82), the old app's: <c>SmilingWolf/wd-vit-tagger-v3</c>, Apache-2.0. <b>At one fixed revision</b>, with
/// size and hash of both files, so everybody gets the same ones and a broken download is noticed. A newer model means new constants here, and what
/// the old one said stays in the library until a picture is checked again.
/// </summary>
internal static class TaggerModel
{
    public const string Repository = "SmilingWolf/wd-vit-tagger-v3";

    /// <summary>What <c>main</c> pointed at on 2026-12-24.</summary>
    public const string Revision = "7f6b584d0bd3f55c4531f14ba3d4761b2bccdc0f";

    public static TaggerFile Model { get; } = new(
        "model.onnx", "wd-vit-tagger-v3.onnx", "model", 378_536_310, "35F23693620B668F4D53FD3C62BF65E40AF739BC52C7EB0FBC49258B58D065B6");

    public static TaggerFile Words { get; } = new(
        "selected_tags.csv", "wd-vit-tagger-v3-tags.csv", "tag list", 308_468, "298633D94D0031D2081C0893F29C82EAB7F0DF00B08483BA8F29D1E979441217");
}
