using System.Collections.Concurrent;
using System.Text.Json;
using DiffusionNexus.Studio.Core.Gallery;
using DiffusionNexus.Studio.Core.Tests.Support;
using FluentAssertions;
using Xunit;

namespace DiffusionNexus.Studio.Core.Tests.Gallery;

/// <summary>
/// Both apps write <c>.favorites.json</c> (#77). <see cref="ImageFavoritesService"/> is a copy of the old app's class, trimmed to
/// what reads and writes: a change of the format that only Studio understands fails here.
/// </summary>
public sealed class OldAppFavoritesContractTests : IDisposable
{
    // Sorted without regard to case; ä, & and + are what the old app's JSON writes in its own way.
    private static readonly string[] Names = ["Apple & pear.png", "b.png", "Käse+Brot.png", "ZEBRA.png", "zoo.mp4"];

    private readonly DatasetFolder _folder = new();

    public OldAppFavoritesContractTests()
    {
        foreach (var folder in new[] { "old", "studio" })
        foreach (var name in Names)
            _folder.Write($@"{folder}\{name}");
    }

    public void Dispose() => _folder.Dispose();

    private sealed class ImageFavoritesService
    {
        private const string FavoritesFileName = ".favorites.json";

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            WriteIndented = true
        };

        private readonly ConcurrentDictionary<string, HashSet<string>> _cache = new(StringComparer.OrdinalIgnoreCase);

        public async Task<IReadOnlySet<string>> GetFavoritesAsync(string folderPath) => await GetOrLoadAsync(NormalizeFolderPath(folderPath));

        public async Task SetFavoriteAsync(string filePath, bool isFavorite)
        {
            var folder = NormalizeFolderPath(Path.GetDirectoryName(filePath)!);
            var fileName = Path.GetFileName(filePath);
            var set = await GetOrLoadAsync(folder);
            var changed = isFavorite ? set.Add(fileName) : set.Remove(fileName);
            if (changed) await PersistAsync(folder, set);
        }

        private async Task<HashSet<string>> GetOrLoadAsync(string normalizedFolder)
        {
            if (_cache.TryGetValue(normalizedFolder, out var cached)) return cached;

            var jsonPath = Path.Combine(normalizedFolder, FavoritesFileName);
            HashSet<string> set;
            if (File.Exists(jsonPath))
            {
                try
                {
                    await using var stream = File.OpenRead(jsonPath);
                    var list = await JsonSerializer.DeserializeAsync<List<string>>(stream);
                    set = new HashSet<string>(list ?? [], StringComparer.OrdinalIgnoreCase);
                }
                catch (JsonException)
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }
                catch (IOException)
                {
                    set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }
            }
            else
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            _cache[normalizedFolder] = set;
            return set;
        }

        private static async Task PersistAsync(string normalizedFolder, HashSet<string> favorites)
        {
            var jsonPath = Path.Combine(normalizedFolder, FavoritesFileName);
            if (favorites.Count == 0)
            {
                if (File.Exists(jsonPath)) File.Delete(jsonPath);
                return;
            }

            var sorted = favorites.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            await using var stream = File.Create(jsonPath);
            await JsonSerializer.SerializeAsync(stream, sorted, SerializerOptions);
        }

        private static string NormalizeFolderPath(string folderPath) =>
            Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private async Task OldAppStars(string folder, IEnumerable<string> names)
    {
        var old = new ImageFavoritesService();
        foreach (var name in names) await old.SetFavoriteAsync(_folder.PathOf(folder, name), true);
    }

    [Fact]
    public async Task WhatStudioWrote_TheOldAppReads()
    {
        GalleryFavorites.Set(_folder.PathOf("studio"), Names, true);

        (await new ImageFavoritesService().GetFavoritesAsync(_folder.PathOf("studio"))).Should().BeEquivalentTo(Names);
    }

    [Fact]
    public async Task WhatTheOldAppWrote_StudioReads()
    {
        await OldAppStars("old", Names);

        var loaded = GalleryFavorites.Load(_folder.PathOf("old"));

        loaded.State.Should().Be(GalleryFavorites.FileState.Valid);
        loaded.Names.Should().BeEquivalentTo(Names);
    }

    [Fact]
    public async Task TheSameNames_AreTheSameBytes()
    {
        await OldAppStars("old", Names.Reverse());
        GalleryFavorites.Set(_folder.PathOf("studio"), [.. Names.Reverse()], true);

        var written = await File.ReadAllBytesAsync(_folder.PathOf("studio", ".favorites.json"));
        written.Should().Equal(await File.ReadAllBytesAsync(_folder.PathOf("old", ".favorites.json")));
        written[0].Should().Be((byte)'[', "no byte order mark");
    }

    [Fact]
    public async Task WhatOneApp_AddsToTheOthersFile_IsThereForBoth()
    {
        await OldAppStars("old", Names[..2]);
        GalleryFavorites.Set(_folder.PathOf("old"), Names[2..4], true);
        await OldAppStars("old", Names[4..]);
        GalleryFavorites.Set(_folder.PathOf("old"), Names[..1], false);

        GalleryFavorites.Load(_folder.PathOf("old")).Names.Should().BeEquivalentTo(Names[1..]);
        (await new ImageFavoritesService().GetFavoritesAsync(_folder.PathOf("old"))).Should().BeEquivalentTo(Names[1..]);
    }
}
