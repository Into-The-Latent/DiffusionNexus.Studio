using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Electron.Services.Closing;
using DiffusionNexus.Studio.Electron.Services.Installs;
using DiffusionNexus.Studio.Engine.Tests.Support;
using DiffusionNexus.Studio.Tests.Support;
using Moq;

namespace DiffusionNexus.Studio.Electron.Tests.Support;

/// <summary>What Studio told Electron's side about its window, in order.</summary>
internal sealed class FakeWindowDoor : IWindowDoor
{
    public List<string> Told { get; } = [];

    /// <summary>The bridge to Electron is gone.</summary>
    public Exception? Failure { get; set; }

    public void Hold(bool isOn, int number) => Tell(isOn ? $"hold {number}" : $"let go {number}");

    public void Shown() => Tell("shown");

    public void Answer(bool closes) => Tell(closes ? "nothing to ask" : "stay");

    public void Close() => Tell("close");

    private void Tell(string what)
    {
        if (Failure is not null) throw Failure;
        lock (Told) Told.Add(what);
    }
}

/// <summary>The real <see cref="StudioClosing"/> between made-up installations and a made-up window (#191).</summary>
internal sealed class ClosingBench
{
    private readonly Mock<IInstallations> _programs = new();
    private InstallationsState _state = InstallationsState.Empty;

    public ClosingBench()
    {
        _programs.SetupGet(p => p.Current).Returns(() => _state);
        Sut = new StudioClosing(_programs.Object, Engine, Clock, Log.For<StudioClosing>());
    }

    public FakeEngine Engine { get; } = new();

    public ManualClock Clock { get; } = new(new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero));

    public TestLog Log { get; } = new();

    public FakeWindowDoor Door { get; } = new();

    public StudioClosing Sut { get; }

    public static InstallationRow Row(string name, ProgramState state, string? said = null, bool isInstalled = false) =>
        new(new Installation(name, name, $@"X:\Fixture\{name}", InstallationKind.ComfyUi, null), state, Said: said,
            Installing: isInstalled ? null : new InstallProgress(5, "Getting the program", 1, 8, state == ProgramState.Waiting ? "another" : null));

    public void Programs(params InstallationRow[] rows)
    {
        _state = new InstallationsState(rows, true);
        _programs.Raise(p => p.Changed += null);
    }

    /// <summary>The window is there, and this is being installed.</summary>
    public ClosingBench With(params InstallationRow[] rows)
    {
        Sut.Watch(Door);
        Programs(rows);
        Door.Told.Clear();
        return this;
    }

    public void Later(int milliseconds = 400) => Clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
}
