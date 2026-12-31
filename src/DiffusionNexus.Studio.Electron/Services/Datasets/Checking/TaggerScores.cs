using System.Runtime.InteropServices;
using DiffusionNexus.Studio.Core.Datasets;
using DiffusionNexus.Studio.Core.Datasets.Checking;
using DiffusionNexus.Studio.Core.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DiffusionNexus.Studio.Electron.Services.Datasets.Checking;

/// <summary>
/// What the picture tagger saw in the pictures of datasets (#141): a file of about 16 KB per picture in Studio's cache, so that a check asks it once for each. It is of
/// one file as it was (path, size and time) and of one revision of the tagger. Nothing here throws: what cannot be read was not looked at, and what cannot
/// be written is known for as long as Studio runs.
/// </summary>
/// <param name="folder">Studio's cache folder for them. May be deleted at any time.</param>
/// <param name="revision">The tagger's.</param>
public sealed class TaggerScores(string folder, string revision, ILogger? logger = null)
{
    private static readonly TimeSpan Unused = TimeSpan.FromDays(90);

    private readonly ILogger _log = logger ?? NullLogger.Instance;
    private readonly FirstOfARow _writeFaults = new();
    private readonly string _of = revision[..Math.Min(8, revision.Length)];

    // Guards all below. Reading a set takes a few milliseconds.
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Half[]> _known = [];

    // What is in no file: it is kept here, whichever version is looked at meanwhile.
    private readonly Dictionary<string, Half[]> _notWritten = [];
    private IReadOnlyList<string>? _words;
    private (string Of, WordScores Scores) _last = ("", WordScores.None);

    private string WordsFile => Path.Combine(folder, $"{_of}-words.txt");

    /// <summary>What is known of these pictures. The same instance as the last time when it is the same.</summary>
    public WordScores Read(IEnumerable<DatasetMedia> pictures)
    {
        ArgumentNullException.ThrowIfNull(pictures);

        lock (_gate)
        {
            if ((_words ??= ReadWords()) is not { } words) return WordScores.None;

            var there = new List<(string Name, string Key, Half[] Scores)>();
            foreach (var picture in pictures)
            {
                var key = DatasetMediaKeys.KeyOf(picture);
                if ((_known.GetValueOrDefault(key) ?? _notWritten.GetValueOrDefault(key) ?? ReadScores(FileOf(key), words.Count)) is { } scores) there.Add((picture.Name, key, scores));
            }

            var of = string.Join('|', there.Select(p => $"{p.Name}|{p.Key}"));
            if (of == _last.Of) return _last.Scores;

            // One version at a time is in memory.
            _known.Clear();
            foreach (var (_, key, scores) in there) _known[key] = scores;
            _last = (of, new WordScores(words, there.DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(p => p.Name, p => p.Scores)));
            return _last.Scores;
        }
    }

    /// <param name="words">The tagger's, in the order of the scores.</param>
    public void Save(DatasetMedia picture, IReadOnlyList<string> words, Half[] scores)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(scores);

        var key = DatasetMediaKeys.KeyOf(picture);
        lock (_gate)
        {
            _words ??= ReadWords();
            var isAnotherList = _words is null || !(ReferenceEquals(_words, words) || _words.SequenceEqual(words, StringComparer.Ordinal));
            if (isAnotherList)
            {
                _known.Clear();
                _notWritten.Clear();
                _words = words;
            }

            _known[key] = scores;
            try
            {
                Directory.CreateDirectory(folder);
                if (isAnotherList || !File.Exists(WordsFile)) Write(WordsFile, path => File.WriteAllLines(path, words));
                Write(FileOf(key), path =>
                {
                    using var file = File.Create(path);
                    file.Write(BitConverter.GetBytes(scores.Length));
                    file.Write(MemoryMarshal.AsBytes(scores.AsSpan()));
                });
                _notWritten.Remove(key);
                _writeFaults.Worked();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _notWritten[key] = scores;
                if (_writeFaults.Failed()) _log.Warning("What the tagger saw could not be kept.", picture.Path, ex);
            }
        }
    }

    /// <summary>Deletes what nobody asked for in 90 days. Never throws.</summary>
    public Task SweepAsync() => Task.Run(() =>
    {
        try
        {
            if (!Directory.Exists(folder)) return;

            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (DateTime.UtcNow - file.LastWriteTimeUtc > Unused) file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Next start.
            _log.Warning("What the tagger saw long ago could not be tidied.", folder, ex);
        }
    });

    private string FileOf(string key) => Path.Combine(folder, $"{_of}-{key}.half");

    // Whole or not at all: Studio may be ended at any moment.
    private static void Write(string path, Action<string> write)
    {
        var unfinished = path + ".new";
        write(unfinished);
        File.Move(unfinished, path, overwrite: true);
    }

    private string[]? ReadWords() => ReadFile(WordsFile, File.ReadAllLines) is { Length: > 0 } words ? words : null;

    private static Half[]? ReadScores(string path, int words)
    {
        if (ReadFile(path, File.ReadAllBytes) is not { } bytes || bytes.Length != sizeof(int) + words * 2 || BitConverter.ToInt32(bytes) != words) return null;

        var scores = MemoryMarshal.Cast<byte, Half>(bytes.AsSpan(sizeof(int))).ToArray();
        return Array.TrueForAll(scores, s => s >= Half.Zero && s <= Half.One) ? scores : null;
    }

    private static T? ReadFile<T>(string path, Func<string, T> read) where T : class
    {
        try
        {
            if (!File.Exists(path)) return null;

            var content = read(path);
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TimeSpan.FromDays(1)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            return content;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
