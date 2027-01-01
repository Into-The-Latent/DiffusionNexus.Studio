using System.Diagnostics;

namespace DiffusionNexus.Studio.Core.Tests.Installations.Updating;

/// <summary>A made-up project with real git: what its makers publish ("there"), and the user's copy of it ("here"). Nothing leaves the PC, and nobody's own git settings count.</summary>
internal sealed class MadeRepository : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("dnx-update-").FullName;
    private int _commits;

    public MadeRepository()
    {
        There = Directory.CreateDirectory(Path.Combine(_root, "there")).FullName;
        Here = Path.Combine(_root, "here");
        Git(There, "init", "-q", "-b", "main");
    }

    /// <summary>A copy of one that was made before: a call of git takes a moment, and every test would make the same.</summary>
    public MadeRepository(MadeRepository made)
    {
        foreach (var file in Directory.EnumerateFiles(made._root, "*", SearchOption.AllDirectories))
        {
            var copy = Path.Combine(_root, Path.GetRelativePath(made._root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy);
        }

        There = Path.Combine(_root, "there");
        Here = Path.Combine(_root, "here");
        var settings = Path.Combine(Here, ".git", "config");
        File.WriteAllText(settings, File.ReadAllText(settings).Replace(new Uri(made.There).AbsoluteUri, new Uri(There).AbsoluteUri));
        foreach (var git in new[] { There, Here })
        {
            // Git leaves out empty folders in a copy, and does not take one without these for its own.
            Directory.CreateDirectory(Path.Combine(git, ".git", "refs", "heads"));
            Directory.CreateDirectory(Path.Combine(git, ".git", "objects"));
        }
    }

    public string There { get; }

    public string Here { get; }

    public string Root => _root;

    /// <summary>What the makers publish next.</summary>
    public void Publish(string file, string text, string? tag = null)
    {
        Write(There, file, text);
        Git(There, "add", "-A");
        Git(There, "commit", "-q", "-m", $"change {++_commits}");
        if (tag is not null) Git(There, "tag", tag);
    }

    public void Withdraw(string file)
    {
        File.Delete(Path.Combine(There, file));
        Git(There, "add", "-A");
        Git(There, "commit", "-q", "-m", $"change {++_commits}");
    }

    public void Install(params string[] more) => Git(_root, ["clone", "-q", .. more, new Uri(There).AbsoluteUri, Here]);

    public static void Write(string folder, string file, string text)
    {
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public string ReadHere(string file) => File.ReadAllText(Path.Combine(Here, file)).Replace("\r\n", "\n");

    public string HeadOf(string folder) => Git(folder, "rev-parse", "HEAD");

    public string Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        foreach (var (name, value) in Own) start.Environment[name] = value;
        using var git = Process.Start(start)!;
        var error = git.StandardError.ReadToEndAsync();
        var output = git.StandardOutput.ReadToEnd().Trim();
        git.WaitForExit();
        return git.ExitCode == 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)}: {error.Result}");
    }

    /// <summary>A git that knows no settings of this PC's user.</summary>
    public static IReadOnlyDictionary<string, string> Own { get; } = new Dictionary<string, string>
    {
        ["GIT_CONFIG_GLOBAL"] = "NUL", ["GIT_CONFIG_NOSYSTEM"] = "1", ["GIT_AUTHOR_NAME"] = "Maker", ["GIT_AUTHOR_EMAIL"] = "maker@example.com", ["GIT_COMMITTER_NAME"] = "Maker", ["GIT_COMMITTER_EMAIL"] = "maker@example.com",
        ["GIT_CONFIG_COUNT"] = "3", ["GIT_CONFIG_KEY_0"] = "maintenance.auto", ["GIT_CONFIG_VALUE_0"] = "false", ["GIT_CONFIG_KEY_1"] = "gc.auto", ["GIT_CONFIG_VALUE_1"] = "0", ["GIT_CONFIG_KEY_2"] = "init.templateDir", ["GIT_CONFIG_VALUE_2"] = ""
    };

    public void Dispose()
    {
        // What git has stored is read-only.
        foreach (var file in new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories)) file.Attributes = FileAttributes.Normal;
        Directory.Delete(_root, recursive: true);
    }
}
