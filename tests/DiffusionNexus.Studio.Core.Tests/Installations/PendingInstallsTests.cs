using DiffusionNexus.Studio.Core.Files;
using DiffusionNexus.Studio.Core.Installations;
using DiffusionNexus.Studio.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Installations;

/// <summary>What Studio remembers of an installation that is not finished (#190).</summary>
public sealed class PendingInstallsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dnx-pending-").FullName;
    private readonly TestLog _log = new();
    private readonly PendingInstalls _sut;

    public PendingInstallsTests() => _sut = New();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Files => Path.Combine(_root, "installing");

    private PendingInstalls New() => new(Files, _log.For<PendingInstalls>());

    private static PendingInstall Some(string name = "My Trainer") => new(Guid.NewGuid().ToString("N"), name, InstallationKind.AiToolkit, Guid.NewGuid(), @"E:\AI\Toolkit", false, true)
    {
        Made = new FileIdentity(7, ulong.MaxValue), End = PendingEnd.Failed, Reason = "Installing PyTorch did not work.", Step = "Installing PyTorch", At = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero), Begun = new DateTimeOffset(2027, 1, 2, 11, 0, 0, TimeSpan.Zero)
    };

    [Fact]
    public void Nothing_is_read_or_made_by_itself()
    {
        _sut.Read().Should().BeEmpty();
        Directory.Exists(Files).Should().BeFalse();
    }

    [Fact]
    public void It_is_all_there_again_until_it_is_forgotten()
    {
        var one = Some();
        var two = Some("Zweiter") with { Begun = one.Begun.AddMinutes(1) };
        _sut.Write(one);
        _sut.Write(two);

        New().Read().Should().Equal(one, two);

        _sut.Forget(one.Id);
        _sut.Forget(one.Id);
        New().Read().Should().Equal(two);
    }

    // A Studio that was killed has written no end.
    [Fact]
    public void One_without_an_end_says_when_it_was_worked_on_last()
    {
        var one = Some() with { End = PendingEnd.None, At = default };
        _sut.Write(one);
        var file = Path.Combine(Files, $"{one.Id}.json");
        var at = new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, at);
        New().Read().Single().At.Should().Be(new DateTimeOffset(at));

        _sut.StillAtWork(one.Id);
        New().Read().Single().At.Should().BeAfter(new DateTimeOffset(at));

        _sut.Forget(one.Id);
        _sut.StillAtWork(one.Id);
        New().Read().Should().BeEmpty();
    }

    // Its folder may be deleted: what somebody has written there by hand leads nowhere.
    [Theory]
    [InlineData("{ half")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{ "id": "NAME", "name": "x", "folder": "Toolkit", "kind": "AiToolkit" }""")]
    [InlineData("""{ "id": "00000000000000000000000000000001", "name": "x", "folder": "E:/AI", "kind": "AiToolkit" }""")]
    [InlineData("""{ "id": "NAME", "name": "x", "folder": "E:/AI", "kind": "Something" }""")]
    public void One_that_cannot_be_read_is_left_out_stays_and_is_said_once(string text)
    {
        Directory.CreateDirectory(Files);
        var name = Guid.NewGuid().ToString("N");
        var file = Path.Combine(Files, $"{name}.json");
        File.WriteAllText(file, text.Replace("NAME", name));
        var good = Some();
        _sut.Write(good);

        _sut.Read().Should().Equal(good);
        _sut.Read().Should().Equal(good);

        File.Exists(file).Should().BeTrue();
        _log.Line("What is known of an unfinished installation could not be read.").Detail.Should().Contain(name);
    }

    [Fact]
    public void Only_one_Studio_works_on_it()
    {
        var (id, other) = (Guid.NewGuid().ToString("N"), New());
        other.IsHeld(id).Should().BeFalse();
        Directory.Exists(Files).Should().BeFalse("asking makes nothing");

        var mine = _sut.Hold(id);
        mine.Should().NotBeNull();
        (other.IsHeld(id), other.Hold(id)).Should().Be((true, null));
        _sut.Read().Should().BeEmpty();

        mine!.Dispose();
        other.IsHeld(id).Should().BeFalse();
        using var next = other.Hold(id);
        next.Should().NotBeNull();
    }

    // The file's own time is a new one after each change of it.
    [Fact]
    public void They_are_in_the_order_they_were_begun()
    {
        var at = new DateTimeOffset(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
        var (first, second) = (Some("first") with { Begun = at }, Some("second") with { Begun = at.AddMinutes(1) });
        _sut.Write(second);
        _sut.Write(first);
        File.SetCreationTimeUtc(Path.Combine(Files, $"{second.Id}.json"), new DateTime(2026, 1, 1));
        New().Read().Select(i => i.Name).Should().Equal("first", "second");
        New().Read()[0].Begun.Should().Be(at);
    }

    [Fact]
    public void What_could_not_be_installed_beside_it_is_kept()
    {
        _sut.Write(Some() with { Missing = ["Triton"], InsteadOf = "other" });
        var read = New().Read().Single();
        (read.Missing!.Single(), read.InsteadOf).Should().Be(("Triton", "other"));
    }

    // A removal that is refused changes the note. Were that its end, what the user has put in since would count as Studio's.
    [Fact]
    public void A_change_of_the_note_later_is_no_later_end()
    {
        var one = Some() with { End = PendingEnd.None, At = default };
        _sut.Write(one);
        var at = new DateTime(2026, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(Files, $"{one.Id}.json"), at);

        _sut.Write(New().Read().Single() with { IsToGo = true });
        _sut.Write(New().Read().Single() with { IsToGo = false });
        New().Read().Single().At.Should().Be(new DateTimeOffset(at));
    }

    [Fact]
    public void One_of_an_older_Studio_stands_where_its_file_was_made()
    {
        var one = Some() with { Begun = default };
        _sut.Write(one);
        File.SetCreationTimeUtc(Path.Combine(Files, $"{one.Id}.json"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        New().Read().Single().Begun.Should().Be(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
    }
}
