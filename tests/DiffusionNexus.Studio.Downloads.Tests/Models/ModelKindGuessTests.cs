using DiffusionNexus.Studio.Civitai.Models;
using DiffusionNexus.Studio.Downloads.Models;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Downloads.Tests.Models;

/// <summary>The kind Studio proposes for a model's file (#46): from Civitai's type, or from a file's name and folders.</summary>
public sealed class ModelKindGuessTests
{
    [Theory]
    [InlineData(CivitaiModelType.VAE, "ae.safetensors", DownloadKind.Vae)]
    [InlineData(CivitaiModelType.VAE, null, DownloadKind.Vae)]
    [InlineData(CivitaiModelType.Checkpoint, "juggernaut.safetensors", DownloadKind.Checkpoint)]
    [InlineData(CivitaiModelType.Checkpoint, null, DownloadKind.Checkpoint)]
    [InlineData(CivitaiModelType.Checkpoint, "x.gguf", DownloadKind.DiffusionModel)]
    [InlineData(CivitaiModelType.Checkpoint, "Flux-Q4_K_M.GGUF", DownloadKind.DiffusionModel)]
    public void FromCivitai_ProposesTheKind(CivitaiModelType type, string? fileName, DownloadKind expected) =>
        ModelKindGuess.FromCivitai(type, fileName).Should().Be(expected);

    [Theory]
    [InlineData(CivitaiModelType.TextualInversion)]
    [InlineData(CivitaiModelType.LORA)]
    [InlineData(CivitaiModelType.Controlnet)]
    [InlineData(CivitaiModelType.Upscaler)]
    [InlineData(CivitaiModelType.Other)]
    public void FromCivitai_AnyOtherType_ProposesNothing(CivitaiModelType type) =>
        ModelKindGuess.FromCivitai(type, "x.safetensors").Should().BeNull();

    [Theory]
    // The folders of the path first.
    [InlineData("split_files/text_encoders/qwen_3_4b.safetensors", DownloadKind.TextEncoder)]
    [InlineData("text_encoder/model.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip/model.safetensors", DownloadKind.TextEncoder)]
    [InlineData("vae/ae.safetensors", DownloadKind.Vae)]
    [InlineData(@"split_files\vae\ae.safetensors", DownloadKind.Vae)]
    [InlineData("VAE/ae.safetensors", DownloadKind.Vae)]
    [InlineData("diffusion_models/flux.safetensors", DownloadKind.DiffusionModel)]
    [InlineData("diffusion_model/flux.safetensors", DownloadKind.DiffusionModel)]
    [InlineData("unet/flux.safetensors", DownloadKind.DiffusionModel)]
    [InlineData("transformer/diffusion_pytorch_model.safetensors", DownloadKind.DiffusionModel)]
    [InlineData("checkpoints/sdxl.safetensors", DownloadKind.Checkpoint)]
    [InlineData("checkpoint/sdxl.safetensors", DownloadKind.Checkpoint)]
    // A folder wins over the file name.
    [InlineData("text_encoders/t5xxl_vae.safetensors", DownloadKind.TextEncoder)]
    [InlineData("vae/clip_l.safetensors", DownloadKind.Vae)]
    // The file name.
    [InlineData("clip_l.safetensors", DownloadKind.TextEncoder)]
    [InlineData("t5xxl_fp16.safetensors", DownloadKind.TextEncoder)]
    [InlineData("umt5_xxl_fp8_e4m3fn_scaled.safetensors", DownloadKind.TextEncoder)]
    [InlineData("sdxl_vae.safetensors", DownloadKind.Vae)]
    [InlineData("wan2.1_vae.safetensors", DownloadKind.Vae)]
    [InlineData("flux1-dev-unet.safetensors", DownloadKind.DiffusionModel)]
    [InlineData("my-checkpoint-v2.safetensors", DownloadKind.Checkpoint)]
    // The rules' order: a text encoder before a VAE.
    [InlineData("clip_vae.safetensors", DownloadKind.TextEncoder)]
    // A GGUF that matched nothing.
    [InlineData("flux-2-klein-9b-Q4_K_M.gguf", DownloadKind.DiffusionModel)]
    [InlineData("models/flux-2-klein-9b-Q4_K_M.GGUF", DownloadKind.DiffusionModel)]
    // A GGUF text encoder stays a text encoder.
    [InlineData("t5-v1_1-xxl-encoder-Q8_0.gguf", DownloadKind.TextEncoder)]
    // Review round 1 of #46 (S4): still as before.
    [InlineData("split_files/diffusion_models/qwen_image_fp8.gguf", DownloadKind.DiffusionModel)]
    [InlineData("text_encoders/qwen_2.5_vl_7b_fp8_scaled.safetensors", DownloadKind.TextEncoder)]
    // Review round 2 of #46 (SMALL 4): a folder wins over "bundled"; an image model's GGUF stays a diffusion model.
    [InlineData("checkpoints/flux_including_t5.safetensors", DownloadKind.Checkpoint)]
    [InlineData("checkpoints/sd3_medium_incl_clips.safetensors", DownloadKind.Checkpoint)]
    [InlineData("qwen-image-Q4_K_M.gguf", DownloadKind.DiffusionModel)]
    [InlineData("Qwen_Image_Edit-Q4_K_M.gguf", DownloadKind.DiffusionModel)]
    [InlineData("qwen-image-edit-2509-Q4_K_M.gguf", DownloadKind.DiffusionModel)]
    [InlineData("Qwen-Image-Lightning-8steps-Q4_K_M.gguf", DownloadKind.DiffusionModel)]
    public void FromFile_ProposesTheKind(string path, DownloadKind expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path)).Should().Be(expected);

    [Theory]
    [InlineData("clipboard_helper.safetensors")]
    [InlineData("model.safetensors")]
    [InlineData("vaeish/model.safetensors")]
    [InlineData("eclipse.safetensors")]
    [InlineData("unetwork.safetensors")]
    [InlineData("split_files/model.safetensors")]
    // Review round 1 of #46 (S4): what is neither of the four, or holds several.
    [InlineData("sd3_medium_incl_clips_t5xxlfp8.safetensors")]
    [InlineData("split_files/clip_vision/clip_vision_h.safetensors")]
    [InlineData("clip_vision_g.safetensors")]
    [InlineData("vae_approx/taef1_decoder.safetensors")]
    [InlineData("mmproj-F16.gguf")]
    [InlineData("Qwen2.5-VL-7B-Instruct-Q8_0.gguf")]
    [InlineData("Qwen3-4B-Q4_K_M.gguf")]
    [InlineData("gemma-3-12b-it-Q4_0.gguf")]
    [InlineData("Meta-Llama-3.1-8B-Q8_0.gguf")]
    [InlineData("mistral-7b.gguf")]
    [InlineData("some-llm-q4.gguf")]
    public void FromFile_NothingToTell_ProposesNothing(string path) =>
        ModelKindGuess.FromFile(path, FileNameOf(path)).Should().BeNull();

    [Fact]
    public void FromFile_WithoutAPath_ReadsTheFileName()
    {
        ModelKindGuess.FromFile(null, "ae_vae.safetensors").Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromFile(null, "model.safetensors").Should().BeNull();
    }

    private static string FileNameOf(string path) => path.Split('/', '\\')[^1];
}
