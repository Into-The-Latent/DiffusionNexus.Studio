using System.Text.Json;
using DiffusionNexus.Studio.Civitai.Models;

namespace DiffusionNexus.Studio.Downloads.Tests.Civitai;

/// <summary>
/// Civitai answers for the offer tests. The first version is the real answer for models/2833924 ("Mihaila Krea") from the
/// old app's test data (<c>AllowCommercialUseJsonConverterTests</c>); the other versions are made up beside it to carry
/// each state: a newer free one, early access, paid for good, and one without a file.
/// </summary>
internal static class CivitaiFixtures
{
    public const int ModelId = 2833924;
    public const int V1 = 3198110, V2 = 3300000, EarlyAccess = 3400000, Paid = 3500000, NoFile = 3600000;
    public const int V1File = 3094942, V2File = 3200000;
    public const string V1Sha = "5B4CD3D7DB3E13E2E8BD8418921EFD8E11C1F5559B43DC0BE78522FEE3F5FC5B";
    public const string V2Sha = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private const string Real = """
        {"id":3198110,"index":0,"name":"V1","baseModel":"Krea 2","baseModelType":"Standard","createdAt":"2026-08-04T16:51:49.483Z","publishedAt":"2026-08-09T15:12:32.918Z","status":"Published","availability":"Public","nsfwLevel":0,"trainedWords":["mihaila"],
         "files":[{"id":3094942,"sizeKB":223231.3515625,"name":"Mihaila Krea V1.safetensors","type":"Model","pickleScanResult":"Success","virusScanResult":"Success","metadata":{"format":"SafeTensor"},"hashes":{"AutoV1":"7FF63543","AutoV2":"5B4CD3D7DB","SHA256":"5B4CD3D7DB3E13E2E8BD8418921EFD8E11C1F5559B43DC0BE78522FEE3F5FC5B","CRC32":"AE78958B","BLAKE3":"1F6CA6FFF94D95F871E8EA7FBD7AB2237FB4F750B77D12E1D3A179987A51D5B8"},"downloadUrl":"https://civitai.com/api/download/models/3198110","primary":true}],
         "images":[{"id":139221483,"url":"https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/15f6397f-5063-4a3f-9c47-3f205c4b41b0/original=true/139221483.jpeg","nsfwLevel":4,"width":768,"height":1152,"hash":"U2BW6.ov03_30exH=Cxt00xt~p0M8^NftAn2","type":"image"},
                   {"id":139221484,"url":"https://image.civitai.com/xG1nkqKTMzGDvpLrqFT7WA/aaaa/original=true/139221484.jpeg","nsfwLevel":1,"width":768,"height":1152,"type":"image","meta":{"prompt":"a woman","seed":42}}],
         "downloadUrl":"https://civitai.com/api/download/models/3198110"}
        """;

    /// <summary>The model page with all five versions; <paramref name="type"/> and <paramref name="nsfw"/> vary it.</summary>
    public static CivitaiModel Model(string type = "LORA", bool nsfw = false, string tags = """["character","woman"]""") =>
        JsonSerializer.Deserialize<CivitaiModel>($$"""
            {"id":{{ModelId}},"name":"Mihaila Krea","description":"<p>OC lora</p>","type":"{{type}}","nsfw":{{(nsfw ? "true" : "false")}},"nsfwLevel":5,
             "creator":{"username":"kestinek","image":"https://image.civitai.com/avatar/kestinek.jpeg"},"tags":{{tags}},
             "modelVersions":[
               {{Real}},
               {"id":{{V2}},"name":"V2","baseModel":"Krea 2","publishedAt":"2026-09-01T00:00:00Z","trainedWords":["mihaila v2"],
                "files":[{"id":{{V2File}},"sizeKB":1024,"name":"Mihaila Krea V2.safetensors","hashes":{"SHA256":"{{V2Sha}}"},"downloadUrl":"https://civitai.com/api/download/models/{{V2}}","primary":true}],
                "images":[{"id":1,"url":"https://image.civitai.com/x/v2.jpeg","nsfwLevel":2,"width":512,"height":512,"type":"image"}]},
               {"id":{{EarlyAccess}},"name":"V3","baseModel":"Krea 2","publishedAt":"2026-10-01T00:00:00Z","earlyAccessDeadline":"2126-01-01T00:00:00Z",
                "paidAccess":{"permanent":false,"endsAt":"2126-01-01T00:00:00Z"},
                "files":[{"id":3300001,"sizeKB":1024,"name":"V3.safetensors","downloadUrl":"https://civitai.com/api/download/models/{{EarlyAccess}}","primary":true}],"images":[]},
               {"id":{{Paid}},"name":"V4","baseModel":"Flux.1 D","publishedAt":"2026-10-15T00:00:00Z","paidAccess":{"permanent":true},
                "files":[{"id":3300002,"sizeKB":1024,"name":"V4.safetensors","downloadUrl":"https://civitai.com/api/download/models/{{Paid}}","primary":true}],"images":[]},
               {"id":{{NoFile}},"name":"V5","baseModel":"Krea 2","publishedAt":"2026-11-01T00:00:00Z","files":[],"images":[]}
             ]}
            """)!;

    // A checkpoint page (#46), made up: its newest version has several model files (Civitai lists the fp8 one first, the
    // primary second), a training ZIP and a file without an address; the older version has one file. Both versions are of
    // <baseModel> unless the older one is given its own (#54: a page with versions of two families).
    public const int CheckpointId = 500;
    public const int CkV2 = 5002, CkV1 = 5001;
    public const int CkPrimary = 50021, CkFp8 = 50022, CkGguf = 50023, CkZip = 50024, CkNoAddress = 50025, CkV1File = 50011;
    public const string CkPrimarySha = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

    public static CivitaiModel Checkpoint(
        string type = "Checkpoint", string primaryName = "ZImage fp16.safetensors", string baseModel = "SDXL 1.0", string? olderBaseModel = null) =>
        JsonSerializer.Deserialize<CivitaiModel>($$"""
            {"id":{{CheckpointId}},"name":"ZImage Turbo","type":"{{type}}","nsfw":false,"creator":{"username":"maker"},"tags":["base model"],
             "modelVersions":[
               {"id":{{CkV2}},"name":"v2","baseModel":"{{baseModel}}","publishedAt":"2026-11-01T00:00:00Z",
                "files":[
                  {"id":{{CkFp8}},"sizeKB":6144,"name":"ZImage fp8.safetensors","type":"Model","metadata":{"fp":"fp8","format":"SafeTensor"},"downloadUrl":"https://civitai.com/api/download/models/{{CkV2}}?type=Model&format=SafeTensor&fp=fp8"},
                  {"id":{{CkPrimary}},"sizeKB":12288,"name":"{{primaryName}}","type":"Model","metadata":{"fp":"fp16","size":"pruned","format":"SafeTensor"},"hashes":{"SHA256":"{{CkPrimarySha}}"},"downloadUrl":"https://civitai.com/api/download/models/{{CkV2}}","primary":true},
                  {"id":{{CkGguf}},"sizeKB":4096,"name":"ZImage-Q4_K_M.gguf","type":"Model","metadata":{"format":"GGUF"},"downloadUrl":"https://civitai.com/api/download/models/{{CkV2}}?type=Model&format=GGUF"},
                  {"id":{{CkZip}},"sizeKB":10,"name":"training.zip","type":"Training Data","downloadUrl":"https://civitai.com/api/download/models/{{CkV2}}?type=Training%20Data"},
                  {"id":{{CkNoAddress}},"sizeKB":10,"name":"hidden.safetensors","type":"Model"}
                ],
                "images":[{"id":7,"url":"https://image.civitai.com/x/ck.jpeg","nsfwLevel":1,"width":512,"height":512,"type":"image"}]},
               {"id":{{CkV1}},"name":"v1","baseModel":"{{olderBaseModel ?? baseModel}}","publishedAt":"2026-10-01T00:00:00Z",
                "files":[{"id":{{CkV1File}},"sizeKB":12288,"name":"ZImage v1.safetensors","type":"Model","downloadUrl":"https://civitai.com/api/download/models/{{CkV1}}","primary":true}],
                "images":[]}
             ]}
            """)!;

    /// <summary>One version as <c>model-versions/{id}</c> answers it, with its model's id.</summary>
    public static CivitaiModelVersion Version(int versionId) =>
        Model().ModelVersions.Single(v => v.Id == versionId) with { ModelId = ModelId };
}
