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
        ModelKindGuess.FromCivitai(type, fileName, null).Should().Be(expected);

    [Theory]
    [InlineData(CivitaiModelType.TextualInversion)]
    [InlineData(CivitaiModelType.LORA)]
    [InlineData(CivitaiModelType.Controlnet)]
    [InlineData(CivitaiModelType.Upscaler)]
    [InlineData(CivitaiModelType.Other)]
    public void FromCivitai_AnyOtherType_ProposesNothing(CivitaiModelType type) =>
        ModelKindGuess.FromCivitai(type, "x.safetensors", null).Should().BeNull();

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
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().Be(expected);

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
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().BeNull();

    [Fact]
    public void FromFile_WithoutAPath_ReadsTheFileName()
    {
        ModelKindGuess.FromFile(null, "ae_vae.safetensors", null).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromFile(null, "model.safetensors", null).Should().BeNull();
    }

    // ---- Review round 3 of #46 (F1): real file names, with what ComfyUI wants (the reviewer's list) ----

    // path in repository (with the name), file name, what ComfyUI wants
    public static TheoryData<string?, string, DownloadKind?> RealNames => new()
    {
        // path in repository (with the name), file name, what ComfyUI wants
        { "sd_xl_base_1.0_0.9vae.safetensors", "sd_xl_base_1.0_0.9vae.safetensors", null },
        { "sd_xl_refiner_1.0_0.9vae.safetensors", "sd_xl_refiner_1.0_0.9vae.safetensors", null },
        { "sd_xl_base_1.0.safetensors", "sd_xl_base_1.0.safetensors", null },
        { "sdxl_vae.safetensors", "sdxl_vae.safetensors", DownloadKind.Vae },
        { "open-clip-xlm-roberta-large-vit-huge-14_visual_fp16.safetensors", "open-clip-xlm-roberta-large-vit-huge-14_visual_fp16.safetensors", null },
        { "flux1-dev.safetensors", "flux1-dev.safetensors", null },
        { "ae.safetensors", "ae.safetensors", null },
        { "flux1-dev-Q4_K_S.gguf", "flux1-dev-Q4_K_S.gguf", DownloadKind.DiffusionModel },
        { "flux1-krea-dev-Q4_K_M.gguf", "flux1-krea-dev-Q4_K_M.gguf", DownloadKind.DiffusionModel },
        { "t5-v1_1-xxl-encoder-Q8_0.gguf", "t5-v1_1-xxl-encoder-Q8_0.gguf", DownloadKind.TextEncoder },
        { "t5xxl_fp16.safetensors", "t5xxl_fp16.safetensors", DownloadKind.TextEncoder },
        { "clip_l.safetensors", "clip_l.safetensors", DownloadKind.TextEncoder },
        { "split_files/diffusion_models/qwen_image_fp8_e4m3fn.safetensors", "qwen_image_fp8_e4m3fn.safetensors", DownloadKind.DiffusionModel },
        { "split_files/text_encoders/qwen_2.5_vl_7b_fp8_scaled.safetensors", "qwen_2.5_vl_7b_fp8_scaled.safetensors", DownloadKind.TextEncoder },
        { "split_files/vae/qwen_image_vae.safetensors", "qwen_image_vae.safetensors", DownloadKind.Vae },
        { "qwen-image-Q4_K_M.gguf", "qwen-image-Q4_K_M.gguf", DownloadKind.DiffusionModel },
        { "Qwen_Image_Edit-2509-Q4_K_M.gguf", "Qwen_Image_Edit-2509-Q4_K_M.gguf", DownloadKind.DiffusionModel },
        { "Qwen2.5-VL-7B-Instruct-Q4_K_M.gguf", "Qwen2.5-VL-7B-Instruct-Q4_K_M.gguf", null },
        { "Qwen2.5-VL-7B-Instruct-mmproj-BF16.gguf", "Qwen2.5-VL-7B-Instruct-mmproj-BF16.gguf", null },
        { "split_files/diffusion_models/wan2.1_t2v_14B_fp16.safetensors", "wan2.1_t2v_14B_fp16.safetensors", DownloadKind.DiffusionModel },
        { "split_files/text_encoders/umt5_xxl_fp8_e4m3fn_scaled.safetensors", "umt5_xxl_fp8_e4m3fn_scaled.safetensors", DownloadKind.TextEncoder },
        { "split_files/clip_vision/clip_vision_h.safetensors", "clip_vision_h.safetensors", null },
        { "split_files/vae/wan_2.1_vae.safetensors", "wan_2.1_vae.safetensors", DownloadKind.Vae },
        { "Wan2_1_VAE_bf16.safetensors", "Wan2_1_VAE_bf16.safetensors", DownloadKind.Vae },
        { "HighNoise/Wan2.2-T2V-A14B-HighNoise-Q4_K_M.gguf", "Wan2.2-T2V-A14B-HighNoise-Q4_K_M.gguf", DownloadKind.DiffusionModel },
        { "umt5-xxl-encoder-Q5_K_M.gguf", "umt5-xxl-encoder-Q5_K_M.gguf", DownloadKind.TextEncoder },
        { "split_files/text_encoders/llava_llama3_fp8_scaled.safetensors", "llava_llama3_fp8_scaled.safetensors", DownloadKind.TextEncoder },
        { "split_files/clip_vision/llava_llama3_vision.safetensors", "llava_llama3_vision.safetensors", null },
        { "hunyuan_video_vae_bf16.safetensors", "hunyuan_video_vae_bf16.safetensors", DownloadKind.Vae },
        { "llava-llama-3-8b-text-encoder-tokenizer-Q4_K_M.gguf", "llava-llama-3-8b-text-encoder-tokenizer-Q4_K_M.gguf", null },
        { "split_files/diffusion_models/z_image_turbo_bf16.safetensors", "z_image_turbo_bf16.safetensors", DownloadKind.DiffusionModel },
        { "split_files/text_encoders/qwen_3_4b.safetensors", "qwen_3_4b.safetensors", DownloadKind.TextEncoder },
        { "z_image_turbo-Q8_0.gguf", "z_image_turbo-Q8_0.gguf", DownloadKind.DiffusionModel },
        { "Qwen3-4B-Q8_0.gguf", "Qwen3-4B-Q8_0.gguf", null },
        { "sd3.5_large.safetensors", "sd3.5_large.safetensors", null },
        { "text_encoders/clip_g.safetensors", "clip_g.safetensors", DownloadKind.TextEncoder },
        { "sd3_medium_incl_clips_t5xxlfp8.safetensors", "sd3_medium_incl_clips_t5xxlfp8.safetensors", null },
        { "checkpoints/sd3_medium_incl_clips_t5xxlfp8.safetensors", "sd3_medium_incl_clips_t5xxlfp8.safetensors", DownloadKind.Checkpoint },
        { "vae/diffusion_pytorch_model.safetensors", "diffusion_pytorch_model.safetensors", DownloadKind.Vae },
        { "split_files/text_encoders/mistral_3_small_flux2_fp8.safetensors", "mistral_3_small_flux2_fp8.safetensors", DownloadKind.TextEncoder },
        { "Mistral-Small-3.2-24B-Instruct-2506-Q4_K_M.gguf", "Mistral-Small-3.2-24B-Instruct-2506-Q4_K_M.gguf", null },
        { "sigclip_vision_patch14_384.safetensors", "sigclip_vision_patch14_384.safetensors", null },
        { "Realistic_Vision_V5.1-inpainting_with_vae.safetensors", "Realistic_Vision_V5.1-inpainting_with_vae.safetensors", null },
        { "checkpoint-1000/pytorch_lora_weights.safetensors", "pytorch_lora_weights.safetensors", null },
        { "hidream-i1-dev-Q4_K_M.gguf", "hidream-i1-dev-Q4_K_M.gguf", DownloadKind.DiffusionModel },
        { "gemma-2-2b-it-Q8_0.gguf", "gemma-2-2b-it-Q8_0.gguf", null },
    };

    [Theory]
    [MemberData(nameof(RealNames))]
    public void FromFile_RealNames(string? path, string name, DownloadKind? wanted) =>
        ModelKindGuess.FromFile(path, name, null).Should().Be(wanted);

    [Theory]
    // A rule word right after a digit is part of a version, not a part of its own (file names only).
    [InlineData("sd_xl_base_1.0_0.9vae.safetensors", null)]
    [InlineData("realisticVisionV51_v51VAE.safetensors", null)]
    [InlineData("v2clip_model.safetensors", null)]
    [InlineData("wan2.1_vae.safetensors", DownloadKind.Vae)]
    [InlineData("vae2/model.safetensors", DownloadKind.Vae)]
    // "with", "baked" and "no" before "vae": a bundled file.
    [InlineData("model_with_vae.safetensors", null)]
    [InlineData("sdxl-baked-vae.safetensors", null)]
    [InlineData("juggernaut_bakedvae.safetensors", null)]
    [InlineData("dreamshaper_8_no_vae.safetensors", null)]
    [InlineData("checkpoints/model_with_vae.safetensors", DownloadKind.Checkpoint)]
    // "visual" is no kind.
    [InlineData("clip_visual.safetensors", null)]
    [InlineData("text_encoders/visual_projection.safetensors", null)]
    // A training run's folder is no checkpoint folder.
    [InlineData("checkpoint-1000/pytorch_lora_weights.safetensors", null)]
    [InlineData("output/checkpoint-250/model.safetensors", null)]
    [InlineData("checkpoints-1000/model.safetensors", DownloadKind.Checkpoint)]
    [InlineData("checkpoint/model.safetensors", DownloadKind.Checkpoint)]
    public void FromFile_RoundThreeRules(string path, DownloadKind? expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().Be(expected);

    private const long MB = 1024L * 1024;

    [Theory]
    [InlineData("sdxl_vae.safetensors")]
    [InlineData("vae/diffusion_pytorch_model.safetensors")]
    public void AVaeProposal_ForAFileAboveTwoGigabytes_IsDropped(string path)
    {
        ModelKindGuess.FromFile(path, FileNameOf(path), 6900 * MB).Should().BeNull();
        ModelKindGuess.FromFile(path, FileNameOf(path), 2048 * MB + 1).Should().BeNull();
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "big_vae.safetensors", 6900 * MB).Should().BeNull();
    }

    [Theory]
    [InlineData("sdxl_vae.safetensors")]
    [InlineData("vae/diffusion_pytorch_model.safetensors")]
    public void AVaeProposal_ForA335MegabyteFile_OrAnUnknownSize_Stays(string path)
    {
        ModelKindGuess.FromFile(path, FileNameOf(path), 335 * MB).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromFile(path, FileNameOf(path), 2048 * MB).Should().Be(DownloadKind.Vae, "2 GB itself is not above");
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "ae.safetensors", 335 * MB).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "ae.safetensors", null).Should().Be(DownloadKind.Vae);
    }

    [Fact]
    public void TheSize_TakesNothingElseAway()
    {
        ModelKindGuess.FromFile("t5xxl_fp16.safetensors", "t5xxl_fp16.safetensors", 9500 * MB).Should().Be(DownloadKind.TextEncoder);
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, "big.safetensors", 22000 * MB).Should().Be(DownloadKind.Checkpoint);
    }

    private static string FileNameOf(string path) => path.Split('/', '\\')[^1];
}
