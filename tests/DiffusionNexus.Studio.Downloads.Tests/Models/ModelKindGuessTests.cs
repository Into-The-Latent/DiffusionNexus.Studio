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
        ModelKindGuess.FromCivitai(type, "Model", fileName, null, "SDXL 1.0").Should().Be(expected);

    [Theory]
    [InlineData(CivitaiModelType.TextualInversion)]
    [InlineData(CivitaiModelType.LORA)]
    [InlineData(CivitaiModelType.Controlnet)]
    [InlineData(CivitaiModelType.Upscaler)]
    [InlineData(CivitaiModelType.Other)]
    public void FromCivitai_AnyOtherType_ProposesNothing(CivitaiModelType type)
    {
        ModelKindGuess.FromCivitai(type, "Model", "x.safetensors", null, "SDXL 1.0").Should().BeNull();
        ModelKindGuess.FromCivitai(type, "Diffusion Model", "x.safetensors", null, "SDXL 1.0").Should().BeNull();
    }

    [Theory]
    // Review round 1 of #54 (F1): the file's own Civitai type (CivitaiModelFile.Type), case and surrounding blanks ignored.
    // A Model, a Pruned Model or no type: the page's rule. A type that names a kind: that kind, on either page.
    [InlineData("Model", DownloadKind.Checkpoint, DownloadKind.Vae)]
    [InlineData("Pruned Model", DownloadKind.Checkpoint, DownloadKind.Vae)]
    [InlineData(null, DownloadKind.Checkpoint, DownloadKind.Vae)]
    [InlineData("", DownloadKind.Checkpoint, DownloadKind.Vae)]
    [InlineData("  ", DownloadKind.Checkpoint, DownloadKind.Vae)]
    [InlineData("Diffusion Model", DownloadKind.DiffusionModel, DownloadKind.DiffusionModel)]
    [InlineData("UNet", DownloadKind.DiffusionModel, DownloadKind.DiffusionModel)]
    [InlineData("Text Encoder", DownloadKind.TextEncoder, DownloadKind.TextEncoder)]
    [InlineData("VAE", DownloadKind.Vae, DownloadKind.Vae)] // on a Checkpoint page such a file is not listed at all
    [InlineData("pruned MODEL", DownloadKind.Checkpoint, DownloadKind.Vae)]
    [InlineData(" text encoder ", DownloadKind.TextEncoder, DownloadKind.TextEncoder)]
    [InlineData("unet", DownloadKind.DiffusionModel, DownloadKind.DiffusionModel)]
    // No model of the four kinds (never listed), and every other type: no proposal, the user chooses.
    [InlineData("Negative", null, null)]
    [InlineData("Config", null, null)]
    [InlineData("Training Data", null, null)]
    [InlineData("Archive", null, null)]
    [InlineData("Enhancement LoRA", null, null)]
    [InlineData("CLIPVision", null, null)]
    [InlineData("Workflow", null, null)]
    [InlineData("Other", null, null)]
    [InlineData("other", null, null)]
    [InlineData("Brand New Type", null, null)]
    public void FromCivitai_TheFilesOwnType_Decides(string? fileType, DownloadKind? onACheckpointPage, DownloadKind? onAVaePage)
    {
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, fileType, "x.safetensors", 1_500_000_000, "SDXL 1.0").Should().Be(onACheckpointPage);
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, fileType, "x.safetensors", 300_000_000, "SDXL 1.0").Should().Be(onAVaePage);
    }

    [Fact]
    public void FromCivitai_AFileTypedVae_IsSizeChecked_AndATypeThatNamesAKindIgnoresTheFamily()
    {
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "VAE", "x.safetensors", 4_000_000_000, null).Should().BeNull();
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, "Diffusion Model", "x.safetensors", 12_000_000_000, "Flux.1 D").Should().Be(DownloadKind.DiffusionModel);
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, "Model", "x.safetensors", 12_000_000_000, "Flux.1 D").Should().BeNull();
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, "Other", "x.gguf", 5_000_000_000, "SDXL 1.0").Should().BeNull("an Other file is the user's to choose, a GGUF too");
    }

    [Fact]
    public void TheFileTypesThatAreNoModel_AreCivitaisSeven() =>
        ModelKindGuess.NotAModelFileTypes.Should().BeEquivalentTo("Negative", "Config", "Training Data", "Archive", "Enhancement LoRA", "CLIPVision", "Workflow");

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
    // The rules' order: a text encoder before a VAE (review round 1 of #54: "clip" alone names no text encoder in a file
    // name any more, so the row names CLIP-L; "clip_vae" is a VAE now).
    [InlineData("clip_l_vae.safetensors", DownloadKind.TextEncoder)]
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
    // #54: an ELLA adapter (an SD 1.5 adapter for a T5 encoder) is no text encoder.
    [InlineData("ella-sd1.5-tsc-t5xl.safetensors")]
    [InlineData("text_encoders/ella-sd1.5-tsc-t5xl.safetensors")]
    // Review round 1 of #54: the word "checkpoint" in a file name is only "saved weights" (this row was a Checkpoint).
    [InlineData("my-checkpoint-v2.safetensors")]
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
    // Review round 4 (SMALL 1): only a folder named exactly "checkpoint" or "checkpoints" is the Checkpoint rule.
    [InlineData("checkpoints-1000/model.safetensors", null)]
    [InlineData("checkpoint/model.safetensors", DownloadKind.Checkpoint)]
    public void FromFile_RoundThreeRules(string path, DownloadKind? expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().Be(expected);

    private const long MB = 1024L * 1024;

    [Theory]
    [InlineData("sdxl_vae.safetensors")]
    [InlineData("vae/diffusion_pytorch_model.safetensors")]
    public void AVaeProposal_ForAFileAboveFourGigabytes_IsDropped(string path)
    {
        // Review round 4 (SMALL 3): the limit is 4 GB.
        ModelKindGuess.FromFile(path, FileNameOf(path), 6900 * MB).Should().BeNull();
        ModelKindGuess.FromFile(path, FileNameOf(path), 4096 * MB + 1).Should().BeNull();
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "Model", "big_vae.safetensors", 6900 * MB, "SDXL 1.0").Should().BeNull();
    }

    [Theory]
    [InlineData("sdxl_vae.safetensors")]
    [InlineData("vae/diffusion_pytorch_model.safetensors")]
    public void AVaeProposal_ForA335MegabyteFile_OrAnUnknownSize_Stays(string path)
    {
        ModelKindGuess.FromFile(path, FileNameOf(path), 335 * MB).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "Model", "ae.safetensors", 335 * MB, null).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "Model", "ae.safetensors", null, null).Should().Be(DownloadKind.Vae);
    }

    [Fact]
    public void AVaeFolder_KeepsAVaeUpToTheHardLimit()
    {
        // A folder that says VAE: only LargestVae applies (review round 1 of #54 moved the 2.8 GB row of the test above here:
        // by its name alone a file that large is no VAE any more).
        const string path = "vae/diffusion_pytorch_model.safetensors";
        ModelKindGuess.FromFile(path, FileNameOf(path), 2_818_839_170).Should().Be(DownloadKind.Vae, "Wan 2.2's VAE is 2.82 GB");
        ModelKindGuess.FromFile(path, FileNameOf(path), ModelKindGuess.LargestVae).Should().Be(DownloadKind.Vae, "the limit itself is not above");
        ModelKindGuess.FromFile(path, FileNameOf(path), ModelKindGuess.LargestVae + 1).Should().BeNull();
    }

    // ---- Review round 1 of #54 (F3): whole checkpoints with "VAE" or "clip" in their name ----

    [Theory]
    // A VAE proposal that rests on the file name alone ends at LargestVaeByName; a checkpoints folder decides again above it.
    [InlineData("sdxl_vae.safetensors", 335_000_000L, DownloadKind.Vae)]
    [InlineData("sdxl_vae.safetensors", ModelKindGuess.LargestVaeByName, DownloadKind.Vae)]
    [InlineData("sdxl_vae.safetensors", ModelKindGuess.LargestVaeByName + 1, null)]
    [InlineData("sdxl_vae.safetensors", null, DownloadKind.Vae)]
    [InlineData("checkpoints/sdxl_vae.safetensors", ModelKindGuess.LargestVaeByName, DownloadKind.Vae)]
    [InlineData("checkpoints/sdxl_vae.safetensors", ModelKindGuess.LargestVaeByName + 1, DownloadKind.Checkpoint)]
    [InlineData("Wan2_2_VAE_bf16.safetensors", 1_410_000_000L, DownloadKind.Vae)] // Wan 2.2's VAE as safetensors, about 1.41 GB
    [InlineData("Wan2.2_VAE.pth", 2_818_839_170L, null)] // the same as .pth, 2.82 GB: accepted, the user chooses
    [InlineData("vae/Wan2.2_VAE.pth", 2_818_839_170L, DownloadKind.Vae)]
    public void AVaeByItsNameAlone_EndsAtOnePointFiveGigabytes(string path, long? size, DownloadKind? expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), size).Should().Be(expected);

    // 11 file names of whole SD 1.5 checkpoints: the first eight real, from Civitai's checkpoint pages (type Model or Pruned
    // Model, their real sizes in bytes), the last three made up by the reviewer (with a pruned fp16 size). None is a VAE or a
    // text encoder, at the root or in a checkpoints folder.
    public static TheoryData<string, long> WholeCheckpointNames => new()
    {
        { "A-Zovya_Photoreal-V3-VAE-pruned.safetensors", 2_299_959_484 },
        { "A-Zovya_RPG_Artist_Tools_V3_VAE_Prune.safetensors", 2_299_933_516 },
        { "Unyielding Grimoire + VAE pruned.safetensors", 2_132_626_066 },
        { "Cuteyukimix-NeoChapter-VAE.ckpt", 2_546_385_027 },
        { "Cuteyukimix-MidChapter-VAE.ckpt", 2_300_166_188 },
        { "CuteYuki-NeoChapter2-VAE.ckpt", 2_300_166_188 },
        { "Babes_1.1_clip_fixed.safetensors", 3_851_762_161 },
        { "Babes_1.1_clip_fixed.ckpt", 3_852_159_159 },
        { "anything-v4.5-vae-swapped-fp16.safetensors", 2_132_626_071 },
        { "dreamshaper_8_clip-fix_pruned.safetensors", 2_132_626_071 },
        { "realisticVision_v51-vae.safetensors", 2_132_626_071 },
    };

    [Theory]
    [MemberData(nameof(WholeCheckpointNames))]
    public void AWholeCheckpointNamedVaeOrClip_IsNoVaeOrTextEncoder(string name, long size)
    {
        ModelKindGuess.FromFile(name, name, size).Should().BeNull();
        ModelKindGuess.FromFile("checkpoints/" + name, name, size).Should().Be(DownloadKind.Checkpoint, "the folder decides again");
        ModelKindGuess.FromFile("models/checkpoints/" + name, name, size).Should().Be(DownloadKind.Checkpoint);
    }

    [Theory]
    // In a file name "clip" names a text encoder only as a clear stem: clip, then -, _, . or nothing, then l or g as a
    // whole part. Review round 2 of #54: not h (a loose "clip_h" is mostly the CLIP-ViT-H image encoder of IP-Adapter and
    // Wan's image-to-video), and nothing else may stand between "clip" and the letter.
    [InlineData("clip_l.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip_g.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip_h.safetensors", null)]
    [InlineData("sd2_clip_h.safetensors", null)]
    [InlineData("clip_h_ipadapter.safetensors", null)]
    [InlineData("clipxl.safetensors", null)]
    [InlineData("clip l.safetensors", null)]
    [InlineData("clip-g.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip.l.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clipl.safetensors", DownloadKind.TextEncoder)]
    [InlineData("CLIP_G.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip_l_fp16.safetensors", DownloadKind.TextEncoder)]
    [InlineData("long_clip_l.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip_l14.safetensors", DownloadKind.TextEncoder)]
    [InlineData("checkpoints/clip_l.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip.safetensors", null)]
    [InlineData("clip_fixed.safetensors", null)]
    [InlineData("clip-fix.safetensors", null)]
    [InlineData("clipfix.safetensors", null)]
    [InlineData("clip_large.safetensors", null)]
    [InlineData("clip_lg.safetensors", null)]
    [InlineData("my_clip_model.safetensors", null)]
    [InlineData("longclip-L.pt", null)]
    [InlineData("v2clip_l.safetensors", null)]
    [InlineData("checkpoints/clip_model.safetensors", DownloadKind.Checkpoint)]
    // A folder named with "clip" still decides; t5, umt5 and text_encoder in a file name stay as they are.
    [InlineData("clip/model.safetensors", DownloadKind.TextEncoder)]
    [InlineData("models/clip/clip_fixed.safetensors", DownloadKind.TextEncoder)]
    [InlineData("t5xxl_fp16.safetensors", DownloadKind.TextEncoder)]
    [InlineData("umt5-xxl-enc-bf16.safetensors", DownloadKind.TextEncoder)]
    [InlineData("my_text_encoder.safetensors", DownloadKind.TextEncoder)]
    public void AClipStem_NamesATextEncoder_TheWordAloneDoesNot(string path, DownloadKind? expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().Be(expected);

    [Theory]
    // Review round 1 of #54: "checkpoint" in a file name is only "saved weights" in machine learning; only a folder whose
    // whole name is checkpoint or checkpoints proposes Checkpoint.
    [InlineData("checkpoint.safetensors", null)]
    [InlineData("checkpoint.pth", null)]
    [InlineData("checkpoint.pt", null)]
    [InlineData("checkpoints.ckpt", null)]
    [InlineData("last-checkpoint.ckpt", null)]
    [InlineData("model_checkpoint.safetensors", null)]
    [InlineData("checkpoint-1000.safetensors", null)]
    [InlineData("ckpt/checkpoint.pt", null)]
    [InlineData("upscaler/checkpoint.pth", null)]
    [InlineData("sam2/checkpoint.pt", null)]
    [InlineData("checkpoint_vae.safetensors", DownloadKind.Vae)]
    [InlineData("checkpoint/model.safetensors", DownloadKind.Checkpoint)]
    [InlineData("checkpoints/checkpoint.safetensors", DownloadKind.Checkpoint)]
    [InlineData("checkpoint-1000/model.safetensors", null)]
    public void TheWordCheckpoint_InAFileName_ProposesNothing(string path, DownloadKind? expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), 500_000_000).Should().Be(expected);

    [Theory]
    // Review round 1 of #54: an OpenVINO export is none of the four kinds (its vae_decoder was a VAE).
    [InlineData("vae_decoder/openvino_model.bin")]
    [InlineData("vae_encoder/openvino_model.bin")]
    [InlineData("text_encoder/openvino_model.bin")]
    [InlineData("unet/openvino_model.bin")]
    [InlineData("openvino/vae/diffusion_pytorch_model.safetensors")]
    public void AnOpenVinoExport_ProposesNothing(string path) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().BeNull();

    [Fact]
    public void TheSize_TakesNothingElseAway()
    {
        ModelKindGuess.FromFile("t5xxl_fp16.safetensors", "t5xxl_fp16.safetensors", 9500 * MB).Should().Be(DownloadKind.TextEncoder);
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, "Model", "big.safetensors", 22000 * MB, "SDXL 1.0").Should().Be(DownloadKind.Checkpoint);
    }

    // ---- Review round 4 of #46: 171 more real file names (the reviewer's list), with what Studio proposes ----

    private const DownloadKind TE = DownloadKind.TextEncoder;
    private const DownloadKind VAE = DownloadKind.Vae;
    private const DownloadKind DM = DownloadKind.DiffusionModel;
    private const DownloadKind CK = DownloadKind.Checkpoint;

    // path in repository (with the name), size in MB (null: unknown), what Studio proposes. Where that is not what ComfyUI
    // wants the comment says so: none instead of a kind is a choice left to the user, never a wrong folder.
    public static TheoryData<string, long?, DownloadKind?> RealNamesRoundFour => new()
    {
        { "t5xxl_fp8_e4m3fn.safetensors", 4700, TE },
        { "t5xxl_fp8_e4m3fn_scaled.safetensors", 4900, TE },
        { "clip_g.safetensors", 1300, TE },
        { "split_files/text_encoders/clip_l.safetensors", 235, TE },
        { "split_files/text_encoders/llama_3.1_8b_instruct_fp8_scaled.safetensors", 8500, TE },
        { "llama_3.1_8b_instruct_fp8_scaled.safetensors", 8500, null }, // ComfyUI wants TE
        { "split_files/text_encoders/gemma_3_12B_it.safetensors", 24000, TE },
        { "qwen_2.5_vl_7b_fp8_scaled.safetensors", 9000, null }, // ComfyUI wants TE
        { "umt5-xxl-enc-bf16.safetensors", 11000, TE },
        { "umt5-xxl-enc-fp8_e4m3fn.safetensors", 6700, TE },
        { "clip_l_hidream.safetensors", 240, TE },
        { "clip_g_hidream.safetensors", 1390, TE },
        { "text_encoder/model.safetensors", 492, TE },
        { "text_encoder_2/model.fp16.safetensors", 1390, TE },
        { "text_encoder_3/model-00001-of-00002.safetensors", 4990, TE },
        { "t5-v1_1-xxl-encoder-f16.gguf", 9500, TE },
        { "umt5-xxl-encoder-Q8_0.gguf", 6000, TE },
        { "ViT-L-14-TEXT-detail-improved-hiT-GmP-TE-only-HF.safetensors", 246, null }, // ComfyUI wants TE
        { "split_files/text_encoders/oldt5_xxl_fp8_e4m3fn_scaled.safetensors", 4900, TE },
        { "oldt5_xxl_fp8_e4m3fn_scaled.safetensors", 4900, null }, // ComfyUI wants TE
        { "byt5_small_glyphxl_fp16.safetensors", 440, null }, // ComfyUI wants TE
        { "t2i/clip_text_encoder/pytorch_model.bin", 1400, TE },
        { "t2i/mt5/pytorch_model.bin", 6600, null }, // ComfyUI wants TE
        { "llava_llama3_fp16.safetensors", 16000, null }, // ComfyUI wants TE
        { "chatglm3-fp16.safetensors", 12500, null }, // ComfyUI wants TE
        { "Qwen2.5-VL-7B-Instruct-UD-Q4_K_XL.gguf", 4700, null }, // ComfyUI wants TE
        { "gemma-3-12b-it-qat-Q4_0.gguf", 6900, null }, // ComfyUI wants TE
        { "CLIP-ViT-H-14-laion2B-s32B-b79K.safetensors", 2500, null },
        { "CLIP-ViT-bigG-14-laion2B-39B-b160k.safetensors", 3700, null },
        { "open_clip_pytorch_model.bin", 3900, null },
        { "open_clip_model.safetensors", 3900, null },
        { "models/image_encoder/model.safetensors", 2500, null },
        { "sdxl_models/image_encoder/model.safetensors", 3700, null },
        { "clip_vision_vit_h.safetensors", 1260, null },
        { "image_encoder/model.safetensors", 1260, null },
        { "clip-vit-large-patch14/model.safetensors", 1700, null },
        { "clip_vision_l.safetensors", 300, null },
        { "wan21NSFWClipVisionH_v10.safetensors", 1260, null },
        { "CLIP-GmP-ViT-L-14/ViT-L-14-GmP-ft-state_dict.pt", 1700, null },
        { "ae.safetensors", 335, null }, // ComfyUI wants VAE
        { "split_files/vae/ae.safetensors", 335, VAE },
        { "flux2-vae.safetensors", 336, VAE },
        { "split_files/vae/flux2-vae.safetensors", 336, VAE },
        { "wan_2.1_vae.safetensors", 254, VAE },
        { "wan2.2_vae.safetensors", 1410, VAE },
        { "Wan2.1_VAE.pth", 508, VAE },
        { "Wan2.2_VAE.pth", 2820, null }, // ComfyUI wants VAE; #54 review round 1: by its name alone above 1.5 GB (was VAE)
        { "Wan2_2_VAE_bf16.safetensors", 1410, VAE },
        { "hunyuan-video-t2v-720p/vae/pytorch_model.pt", 986, VAE },
        { "hunyuanvideo15_vae_fp16.safetensors", 2400, null }, // ComfyUI wants VAE; #54 review round 1: by its name alone above 1.5 GB (was VAE)
        { "vae-ft-mse-840000-ema-pruned.safetensors", 335, VAE },
        { "vae-ft-ema-560000-ema-pruned.ckpt", 335, VAE },
        { "Anything-V3.0.vae.pt", 823, VAE },
        { "anything-v4.0.vae.pt", 823, VAE },
        { "Counterfeit-V2.5.vae.pt", 823, VAE },
        { "orangemix.vae.pt", 823, VAE },
        { "kl-f8-anime2.ckpt", 405, null }, // ComfyUI wants VAE
        { "ClearVAE_V2.3.safetensors", 335, null }, // ComfyUI wants VAE
        { "sdxl.vae.safetensors", 335, VAE },
        { "t2i/sdxl-vae-fp16-fix/diffusion_pytorch_model.safetensors", 335, VAE },
        { "vae_1_0/diffusion_pytorch_model.safetensors", 335, VAE },
        { "split_files/vae/mochi_vae.safetensors", 920, VAE },
        { "split_files/vae/hunyuan_image_2.1_vae_fp16.safetensors", 400, VAE },
        { "LTX2_video_vae_bf16.safetensors", 2400, null }, // ComfyUI wants VAE; #54 review round 1: by its name alone above 1.5 GB (was VAE)
        { "cosmos_cv8x8x8_1.0.safetensors", 400, null }, // ComfyUI wants VAE
        { "taesd_decoder.pth", 5, null },
        { "vae_approx/taesdxl_decoder.pth", 5, null },
        { "taef1_decoder.safetensors", 5, null },
        { "lighttaew2_1.safetensors", 22, null },
        { "flux1-dev-fp8-e4m3fn.safetensors", 11900, null }, // ComfyUI wants DM
        { "flux1-kontext-dev.safetensors", 23800, null }, // ComfyUI wants DM
        { "split_files/diffusion_models/flux1-krea-dev_fp8_scaled.safetensors", 11900, DM },
        { "split_files/diffusion_models/flux2_dev_fp8mixed.safetensors", 35000, DM },
        { "flux2-dev-Q4_K_M.gguf", 18000, DM },
        { "flux1-fill-dev-Q8_0.gguf", 12700, DM },
        { "Wan2.2-I2V-A14B-LowNoise-Q8_0.gguf", 15400, DM },
        { "wan2.2_i2v_high_noise_14B_fp8_scaled.safetensors", 14300, null }, // ComfyUI wants DM
        { "Wan2_1-T2V-14B_fp8_e4m3fn.safetensors", 14300, null }, // ComfyUI wants DM
        { "Wan2.1_14B_VACE-Q8_0.gguf", 17000, DM },
        { "hunyuan-video-t2v-720p/transformers/mp_rank_00_model_states.pt", 25600, null }, // ComfyUI wants DM
        { "hunyuan-video-t2v-720p-Q4_K_M.gguf", 7900, DM },
        { "ltxv-13b-0.9.8-distilled-Q4_K_M.gguf", 8000, DM },
        { "Chroma1-HD-Q8_0.gguf", 9600, DM },
        { "hidream_i1_full_fp8.safetensors", 17000, null }, // ComfyUI wants DM
        { "sdxl_lightning_4step_unet.safetensors", 5100, DM },
        { "Hyper-SDXL-1step-Unet-Comfyui.fp16.safetensors", 5100, DM },
        { "unet/diffusion_pytorch_model.fp16.safetensors", 5100, DM },
        { "transformer/diffusion_pytorch_model-00001-of-00003.safetensors", 9900, DM },
        { "Qwen-Image-Edit-2509-Q8_0.gguf", 21800, DM },
        { "qwen-image-edit-2511-Q4_K_M.gguf", 13000, DM },
        { "Z-Image-Turbo-Q8_0.gguf", 7200, DM },
        { "HunyuanImage-2.1-Q4_K_M.gguf", 10000, DM },
        { "Phantom_Wan_14B-Q4_K_M.gguf", 9000, DM },
        { "wan2.2_ti2v_5B_fp16.safetensors", 10000, null }, // ComfyUI wants DM
        { "iclight_sd15_fc_unet_ldm.safetensors", 1700, DM },
        { "ace_step_transformer/diffusion_pytorch_model.safetensors", 6600, DM }, // ComfyUI wants null
        { "v1-5-pruned-emaonly-fp16.safetensors", 2100, null }, // ComfyUI wants CK
        { "sd3.5_large_fp8_scaled.safetensors", 14900, null }, // ComfyUI wants CK
        { "sd3.5_medium_incl_clips_t5xxlfp8scaled.safetensors", 10900, null }, // ComfyUI wants CK
        { "ponyDiffusionV6XL_v6StartWithThisOne.safetensors", 6900, null }, // ComfyUI wants CK
        { "illustriousXL_v01.safetensors", 6900, null }, // ComfyUI wants CK
        { "noobaiXLNAIXL_vPred10Version.safetensors", 6900, null }, // ComfyUI wants CK
        { "realvisxlV50_v50LightningBakedvae.safetensors", 6900, null }, // ComfyUI wants CK
        { "epicrealism_naturalSinRC1VAE.safetensors", 2100, null }, // ComfyUI wants CK
        { "ponyRealism_V22MainVAE.safetensors", 6900, null }, // ComfyUI wants CK
        { "realisticVisionV60B1_v51HyperVAE.safetensors", 2100, null }, // ComfyUI wants CK
        { "Realistic_Vision_V6.0_NV_B1_fp16.safetensors", 2100, null }, // ComfyUI wants CK
        { "Realistic_Vision_V5.1_fp16-no-ema.safetensors", 2100, null }, // ComfyUI wants CK
        { "Realistic_Vision_V5.1-inpainting_fp16-no-ema.safetensors", 2100, null }, // ComfyUI wants CK
        { "anything-v4.5-vae-swapped.safetensors", 4270, null }, // ComfyUI wants CK
        { "anything-v4.5-vae-swapped.safetensors", null, VAE }, // ComfyUI wants CK
        { "AbsoluteReality_1.8.1_pruned.safetensors", 2100, null }, // ComfyUI wants CK
        { "sd-v1-5-inpainting.ckpt", 4270, null }, // ComfyUI wants CK
        { "512-inpainting-ema.safetensors", 5200, null }, // ComfyUI wants CK
        { "v2-1_768-ema-pruned.safetensors", 5200, null }, // ComfyUI wants CK
        { "sd_xl_turbo_1.0_fp16.safetensors", 6900, null }, // ComfyUI wants CK
        { "svd_xt.safetensors", 9500, null }, // ComfyUI wants CK
        { "ltx-video-2b-v0.9.5.safetensors", 6300, null }, // ComfyUI wants CK
        { "ltx-2-19b-dev-fp8.safetensors", 27000, null }, // ComfyUI wants CK
        { "flux1-dev-fp8.safetensors", 17200, null }, // ComfyUI wants CK
        { "flux1-schnell-fp8.safetensors", 17200, null }, // ComfyUI wants CK
        { "Juggernaut-XL_v9_RunDiffusionPhoto_v2.safetensors", 7100, null }, // ComfyUI wants CK
        { "RealVisXL_V4.0.safetensors", 6900, null }, // ComfyUI wants CK
        { "DreamShaperXL_Turbo_v2_1.safetensors", 6900, null }, // ComfyUI wants CK
        { "sdxlUnstableDiffusers_v11Rundiffusion.safetensors", 6900, null }, // ComfyUI wants CK
        { "ace_step_v1_3.5b.safetensors", 7700, null }, // ComfyUI wants CK
        { "stable_cascade_stage_b.safetensors", 6200, null }, // ComfyUI wants CK
        { "hunyuan_dit_1.2.safetensors", 8200, null }, // ComfyUI wants CK
        { "checkpoints/model.ckpt", 4000, CK },
        { "diffusion_pytorch_model_promax.safetensors", 2500, null },
        { "controlnet/diffusion_pytorch_model.safetensors", 1400, null },
        { "ControlNetModel/diffusion_pytorch_model.safetensors", 2500, null },
        { "control_v11f1p_sd15_depth.pth", 1400, null },
        { "flux-depth-controlnet-v3.safetensors", 1500, null },
        { "Qwen-Image-InstantX-ControlNet-Union.safetensors", 3500, null },
        { "split_files/model_patches/qwen_image_canny_diffsynth_controlnet.safetensors", 2400, null },
        { "ip-adapter-plus_sdxl_vit-h.safetensors", 850, null },
        { "ip-adapter-faceid-plusv2_sd15.bin", 150, null },
        { "ip_adapter.safetensors", 900, null },
        { "4x-UltraSharp.pth", 67, null },
        { "RealESRGAN_x4plus_anime_6B.pth", 18, null },
        { "4xNomos8kSCHAT-L.pth", 330, null },
        { "2x-AnimeSharpV4_RCAN.safetensors", 30, null },
        { "mm_sd_v15_v2.ckpt", 1800, null },
        { "v3_sd15_mm.ckpt", 1600, null },
        { "AnimateLCM_sd15_t2v.ckpt", 1800, null },
        { "hsxl_temporal_layers.f16.safetensors", 470, null },
        { "EasyNegative.safetensors", 1, null },
        { "negativeXL_D.safetensors", 1, null },
        { "lcm-lora-sdxl/pytorch_lora_weights.safetensors", 394, null },
        { "Wan21_CausVid_14B_T2V_lora_rank32.safetensors", 320, null },
        { "Wan2.2-Lightning_T2V-A14B-4steps-lora_HIGH_fp16.safetensors", 600, null },
        { "lightx2v_I2V_14B_480p_cfg_step_distill_rank64_bf16.safetensors", 740, null },
        { "Qwen-Image-Lightning-8steps-V1.1.safetensors", 1700, null },
        { "Hyper-FLUX.1-dev-8steps-lora.safetensors", 1400, null },
        { "flux1-redux-dev.safetensors", 130, null },
        { "sam_vit_h_4b8939.pth", 2560, null },
        { "process_checkpoint/det/yolov10m.onnx", 60, null },
        { "process_checkpoint/pose2d/vitpose_h_wholebody.onnx", 2500, null },
        { "process_checkpoint/sam2/sam2_hiera_large.pt", 900, null },
        { "depth_anything_v2_vitl.pth", 1300, null },
        { "face_yolov8m.pt", 52, null },
        { "pulid_flux_v0.9.1.safetensors", 1100, null },
        { "split_files/latent_upscale_models/ltx-2-spatial-upscaler-x2-1.0.safetensors", 1000, null },
        { "ltxv-spatial-upscaler-0.9.7.safetensors", 500, null },
        { "split_files/audio_encoders/wav2vec2_large_english_fp16.safetensors", 630, null },
        { "music_dcae_f8c8/diffusion_pytorch_model.safetensors", 300, null },
        { "vae/config.json", 1, null },
        { "text_encoder/config.json", 1, null },
        { "tokenizer/vocab.json", 1, null },
        { "vae_decoder/model.onnx", 200, null },
    };

    [Theory]
    [MemberData(nameof(RealNamesRoundFour))]
    public void FromFile_RealNames_RoundFour(string path, long? sizeMb, DownloadKind? proposed) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), sizeMb * MB).Should().Be(proposed);

    [Theory]
    // BIG 2: CLIP vision files are no text encoders.
    [InlineData("CLIP-ViT-H-14-laion2B-s32B-b79K.safetensors", null)]
    [InlineData("CLIP-ViT-bigG-14-laion2B-39B-b160k.safetensors", null)]
    [InlineData("open_clip_pytorch_model.bin", null)]
    [InlineData("open_clip_model.safetensors", null)]
    [InlineData("open-clip-model.safetensors", null)]
    [InlineData("clip-vit-large-patch14/model.safetensors", null)]
    [InlineData("clip_l.safetensors", DownloadKind.TextEncoder)]
    [InlineData("clip_g.safetensors", DownloadKind.TextEncoder)]
    [InlineData("split_files/text_encoders/clip_l.safetensors", DownloadKind.TextEncoder)]
    // SMALL 1: a folder that only holds the word is no checkpoint folder.
    [InlineData("process_checkpoint/det/yolov10m.onnx", null)]
    [InlineData("process_checkpoint/pose2d/vitpose_h_wholebody.onnx", null)]
    [InlineData("process_checkpoint/sam2/sam2_hiera_large.pt", null)]
    [InlineData("checkpoints/model.ckpt", DownloadKind.Checkpoint)]
    [InlineData("Checkpoints/model.safetensors", DownloadKind.Checkpoint)]
    // SMALL 2: only a model file is proposed a kind.
    [InlineData("vae/config.json", null)]
    [InlineData("text_encoder/config.json", null)]
    [InlineData("vae_decoder/model.onnx", null)]
    [InlineData("tokenizer/vocab.json", null)]
    [InlineData("vae/diffusion_pytorch_model.safetensors", DownloadKind.Vae)]
    public void FromFile_RoundFourRules(string path, DownloadKind? expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), null).Should().Be(expected);

    [Fact]
    public void TheVaeGuards_OnRealFiles()
    {
        // Review round 1 of #54: Wan 2.2's .pth VAE (2.82 GB) was a VAE by its name; above LargestVaeByName a name alone
        // proposes nothing (a whole SD 1.5 checkpoint named "…-VAE" starts at about 2 GB). In a vae folder it is one.
        ModelKindGuess.FromFile("Wan2.2_VAE.pth", "Wan2.2_VAE.pth", 2_818_839_170).Should().BeNull();
        ModelKindGuess.FromFile("vae/Wan2.2_VAE.pth", "Wan2.2_VAE.pth", 2_818_839_170).Should().Be(DownloadKind.Vae);
        ModelKindGuess.FromFile("anything-v4.5-vae-swapped.safetensors", "anything-v4.5-vae-swapped.safetensors", 4270 * MB).Should().BeNull();
    }

    // ---- Review round 4 (BIG 1): a Civitai "Checkpoint" is one only for a family whose checkpoints are whole ----

    public static TheoryData<string?, DownloadKind?> CivitaiBaseModels => new()
    {
        { "SDXL 1.0", CK }, { "SDXL Lightning", CK }, { "Pony", CK }, { "Illustrious", CK }, { "NoobAI", CK },
        { "SD 1.5", CK }, { "SD 2.1", CK }, { "sdxl 1.0", CK }, { "Pony V7", null }, { "pony v7", null },
        { "Flux.1 D", null }, { "Flux.1 Krea", null }, { "Qwen", null }, { "ZImageTurbo", null }, { "Wan Video 14B t2v", null },
        { "Hunyuan Video", null }, { "Chroma", null }, { "HiDream", null }, { "SD 3.5", null }, { "Brand New 9", null }, { null, null },
        { "", null },
    };

    [Theory]
    [MemberData(nameof(CivitaiBaseModels))]
    public void FromCivitai_ACheckpoint_IsOneOnlyForAWholeFamily(string? baseModel, DownloadKind? expected)
    {
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, "Model", "model.safetensors", 6900 * MB, baseModel).Should().Be(expected);
        ModelKindGuess.FromCivitai(CivitaiModelType.Checkpoint, "Model", "model-Q4_K_M.gguf", 6900 * MB, baseModel).Should().Be(DownloadKind.DiffusionModel);
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "Model", "ae.safetensors", 335 * MB, baseModel).Should().Be(DownloadKind.Vae);
    }

    // ---- #54, the review's leftovers (review round 5 of #46) ----

    [Theory]
    // Point 3: the limit sits below a whole SD 1.5 checkpoint, 4,265,146,304 bytes ("4.27 GB"), which is under 4 GiB.
    // Review round 1 of #54: a folder or Civitai's type says VAE here; the file name alone ends at LargestVaeByName (the
    // name's line went to AVaeByItsNameAlone_EndsAtOnePointFiveGigabytes).
    [InlineData(2_818_839_170L, DownloadKind.Vae)] // Wan 2.2's VAE, 2.82 GB
    [InlineData(3_400_000_000L, DownloadKind.Vae)]
    [InlineData(4_265_146_304L, null)]
    public void TheVaeGuard_SitsBelowAWholeSd15Checkpoint(long size, DownloadKind? expected)
    {
        ModelKindGuess.FromFile("vae/diffusion_pytorch_model.safetensors", "diffusion_pytorch_model.safetensors", size).Should().Be(expected);
        ModelKindGuess.FromCivitai(CivitaiModelType.VAE, "Model", "ae.safetensors", size, null).Should().Be(expected);
    }

    [Theory]
    // Point 6: a file name that clearly names a text encoder or a VAE wins over a checkpoints folder.
    [InlineData("checkpoints/t5xxl_fp16.safetensors", null, DownloadKind.TextEncoder)]
    [InlineData("checkpoints/sdxl_vae.safetensors", null, DownloadKind.Vae)]
    [InlineData("models/checkpoints/clip_l.safetensors", null, DownloadKind.TextEncoder)]
    [InlineData("checkpoints/Wan2_2_VAE_bf16.safetensors", 1_410_000_000L, DownloadKind.Vae)]
    // A name that only looks like one stays in the folder's kind: a version's "0.9vae", a bundled file, a size no VAE has.
    // Review round 1 of #54: and a VAE by its name alone above LargestVaeByName (this row was a VAE).
    [InlineData("Checkpoints/Wan2.2_VAE.pth", 2_818_839_170L, DownloadKind.Checkpoint)]
    [InlineData("checkpoints/Babes_1.1_clip_fixed.safetensors", null, DownloadKind.Checkpoint)]
    [InlineData("checkpoints/sd_xl_base_1.0_0.9vae.safetensors", null, DownloadKind.Checkpoint)]
    [InlineData("checkpoints/model_with_vae.safetensors", null, DownloadKind.Checkpoint)]
    [InlineData("checkpoints/sd3_medium_incl_clips_t5xxlfp8.safetensors", null, DownloadKind.Checkpoint)]
    [InlineData("checkpoints/anything-v4.5-vae-swapped.safetensors", 4_265_146_304L, DownloadKind.Checkpoint)]
    [InlineData("checkpoints/flux1-dev-unet.safetensors", null, DownloadKind.Checkpoint)]
    [InlineData("models/checkpoints/SDXL/juggernautXL_v9.safetensors", null, DownloadKind.Checkpoint)]
    // Another folder still wins over the name.
    [InlineData("vae/clip_l.safetensors", null, DownloadKind.Vae)]
    [InlineData("text_encoders/t5xxl_vae.safetensors", null, DownloadKind.TextEncoder)]
    public void FromFile_AClearName_WinsOverACheckpointsFolder(string path, long? size, DownloadKind expected) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), size).Should().Be(expected);

    // Point 6: the review's extra names (round 5 of #46), 78 file names: real ones and made-up edge cases (big_vae, a folder
    // only named like checkpoints, a trailing blank, a .part, a config, the review's two "WRONG?" placements), with what
    // Studio proposes. Size in bytes (null: unknown). Where that is not what ComfyUI wants the comment says so: none instead
    // of a kind is a choice left to the user, never a wrong folder.
    public static TheoryData<string, long?, DownloadKind?> RealNamesRoundFive => new()
    {
        { "clip/clip_l.safetensors", null, TE },
        { "models/clip/t5xxl_fp8_e4m3fn.safetensors", null, TE },
        { "clip_vision_g.safetensors", null, null },
        { "ViT-L-14.pt", null, null },
        { "checkpoints/t5xxl_fp16.safetensors", null, TE }, // the review's "WRONG?", decided: a clear name wins over the folder
        { "vae/model.fp16.safetensors", null, VAE },
        { "ae.sft", 335_304_388, null }, // ComfyUI wants VAE
        { "flux1-dev.sft", 23_802_932_552, null }, // ComfyUI wants DM
        { "text_encoder/pytorch_model.bin", null, TE },
        { "unet/diffusion_pytorch_model.fp16.safetensors", null, DM },
        { "CLIP_L.SAFETENSORS", null, TE },
        { "checkpoint.safetensors", null, null }, // #54 review round 1: "checkpoint" in a file name proposes nothing (was CK)
        { "my_checkpoints/model.safetensors", null, null },
        { "models/checkpoints/sd_xl_base_1.0.safetensors", 6_938_078_334, CK },
        { "big_vae.safetensors", 3_900_000_000, null }, // point 3: above 3.5 GB (the review's table had the 4 GiB limit)
        { "big_vae.safetensors", 4_100_000_000, null }, // point 3
        { "big_vae.safetensors", 4L * 1024 * 1024 * 1024 + 1, null },
        { "anything-v4.5-vae-swapped.safetensors", 4_265_146_304, null }, // point 3; ComfyUI wants CK
        { "text_encoders/ViT-L-14-TEXT-detail-improved-hiT-GmP-TE-only-HF.safetensors", null, null }, // ComfyUI wants TE
        { "ViT-L-14-TEXT-detail-improved-hiT-GmP-TE-only-HF.safetensors", null, null }, // ComfyUI wants TE
        { "ella-sd1.5-tsc-t5xl.safetensors", null, null }, // point 4
        { "text_encoder_3/model-00001-of-00002.safetensors", null, TE },
        { "models/image_encoder/model.safetensors", null, null },
        { "sigclip_vision_patch14_384.safetensors", null, null },
        { "taesd_decoder.safetensors", null, null },
        { "taef1_decoder.pth", null, null },
        { "t5-v1_1-xxl-encoder-Q5_K_M.gguf", null, TE },
        { "umt5-xxl-encoder-Q8_0.gguf", null, TE },
        { "Qwen2.5-VL-7B-Instruct-Q4_K_M.gguf", null, null }, // ComfyUI wants TE
        { "Qwen_Image_Distill-Q4_K_S.gguf", null, DM },
        { "HiDream-I1-Full-Q4_K_M.gguf", null, DM },
        { "Wan2_1_VAE_bf16.safetensors", 253_806_278, VAE },
        { "umt5-xxl-enc-bf16.safetensors", null, TE },
        { "models_t5_umt5-xxl-enc-bf16.pth", null, TE },
        { "Wan2.2_VAE.pth", 2_818_839_170, null }, // ComfyUI wants VAE; #54 review round 1: by its name alone above 1.5 GB (was VAE)
        { "mochi_preview_vae_bf16.safetensors", 362_000_000, VAE },
        { "text_encoders/oldt5_xxl_fp8_e4m3fn_scaled.safetensors", null, TE },
        { "oldt5_xxl_fp8_e4m3fn_scaled.safetensors", null, null }, // ComfyUI wants TE
        { "t5_base.safetensors", null, TE },
        { "gemma_2_2b_fp16.safetensors", null, null }, // ComfyUI wants TE
        { "clip_l_hidream.safetensors", null, TE },
        { "vae_1_0/diffusion_pytorch_model.safetensors", null, VAE },
        { "safety_checker/model.safetensors", null, null },
        { "VAEs/orangemix.vae.pt", null, VAE },
        { "vae/kl-f8-anime2.ckpt", null, VAE },
        { "sam_vit_h_4b8939.pth", null, null },
        { "depth_anything_vitl14.pth", null, null },
        { "ip-adapter-plus_sdxl_vit-h.bin", null, null },
        { "learned_embeds.bin", null, null },
        { "sdxl_lightning_8step_unet.safetensors", null, DM },
        { "checkpoints/sdxl_vae.safetensors", null, VAE }, // the review's "WRONG?", decided: a clear name wins over the folder
        { "unet/model.onnx", null, null },
        { "transformer/diffusion_pytorch_model-00001-of-00003.safetensors", null, DM },
        { "text_encoder_2/model.fp16.safetensors", null, TE },
        { "controlnet/diffusion_pytorch_model.safetensors", null, null },
        { "clip-vit-large-patch14/model.safetensors", null, null },
        { "Checkpoints/v1-5-pruned-emaonly.safetensors", 4_265_146_304, CK },
        { "models/Stable-diffusion/realisticVisionV60B1_v51VAE.safetensors", null, null }, // ComfyUI wants CK
        { "models/VAE/vae-ft-mse-840000-ema-pruned.safetensors", null, VAE },
        { "flux1-dev-Q8_0.GGUF", null, DM },
        { "vae/diffusion_pytorch_model.bin", null, VAE },
        { "unet/diffusion_pytorch_model.bin", null, DM },
        { "Qwen-Image-Edit-2509-Q4_K_M.gguf", null, DM },
        { "Qwen3-4B-Q4_K_M.gguf", null, null }, // ComfyUI wants TE
        { "z_image_turbo-Q4_K_M.gguf", null, DM },
        { "vae/ae.sft", 335_304_388, VAE },
        { "clip/ViT-L-14-TEXT-detail-improved-hiT-GmP-TE-only-HF.safetensors", null, null }, // ComfyUI wants TE
        { "checkpoints/clip_vision/clip_vision_h.safetensors", null, null },
        { "checkpoints/text_encoders/clip_l.safetensors", null, TE },
        { "models/checkpoints/SDXL/juggernautXL_v9.safetensors", null, CK },
        { "my-checkpoints/x.safetensors", null, null },
        { "clip/clip_vision_g.safetensors", null, null },
        { "longclip-L.pt", null, null },
        { "t5xxl_fp16.sft", null, TE },
        { "checkpoints/model_index.json", null, null },
        { "vae/config.json", null, null },
        { "vae.safetensors.part", null, null },
        { "clip_l.safetensors ", null, null }, // ComfyUI wants TE; a trailing blank is no model file's ending
    };

    [Theory]
    [MemberData(nameof(RealNamesRoundFive))]
    public void FromFile_RealNames_RoundFive(string path, long? sizeBytes, DownloadKind? proposed) =>
        ModelKindGuess.FromFile(path, FileNameOf(path), sizeBytes).Should().Be(proposed);

    private static string FileNameOf(string path) => path.Split('/', '\\')[^1];
}
