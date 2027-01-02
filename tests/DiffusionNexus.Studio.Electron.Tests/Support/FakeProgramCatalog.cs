using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Engine.Programs;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>Two programs, and a PC that has everything unless a test says something else.</summary>
internal sealed class FakeProgramCatalog : IProgramCatalog
{
    public static readonly InstallableProgram Toolkit = new(Guid.Parse("11111111-1111-1111-1111-111111111111"), InstallationKind.AiToolkit, "AI-Toolkit", "Trains LoRAs", "Trains LoRAs from your own pictures.", 10L << 30);
    public static readonly InstallableProgram Comfy = new(Guid.Parse("22222222-2222-2222-2222-222222222222"), InstallationKind.ComfyUi, "ComfyUI", "Empty, with its Manager", "Makes pictures and videos.", 7L << 30);

    public List<InstallableProgram> All { get; } = [Toolkit, Comfy];

    /// <summary>What a folder the user chose becomes.</summary>
    public Func<string?, string> Folder { get; set; } = f => f ?? @"E:\AI\New";

    public Func<ProgramOffer, ProgramOffer> But { get; set; } = o => o;

    public Exception? Error { get; set; }

    public Task Until { get; set; } = Task.CompletedTask;

    public List<(string? Folder, IReadOnlyList<string> Beside)> Asked { get; } = [];

    public Task<IReadOnlyList<InstallableProgram>> ListAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<InstallableProgram>>([.. All]);

    public async Task<ProgramOffer?> OfferAsync(Guid id, string? folder, IReadOnlyList<string> beside, CancellationToken ct = default)
    {
        Asked.Add((folder, beside));
        var until = Until;
        await until;
        if (Error is not null) throw Error;
        if (All.FirstOrDefault(p => p.Id == id) is not { } program) return null;

        var home = Folder(folder);
        return But(new ProgramOffer(program, home, Path.Combine(home, program.Name), 812L << 30, [], null, false, null));
    }
}
