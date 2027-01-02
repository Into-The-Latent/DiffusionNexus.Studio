using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>One check that ran, for the line about the last one and for comparing.</summary>
/// <param name="Number">Of a check before there was a rating (#200): 0 to 100.</param>
/// <param name="Rating">Null also when not enough was looked at for one.</param>
public sealed record CheckedOnce(DateTime AtUtc, int? Number, int Fixes, int Looks, int Notes, DatasetLevel? Rating = null);

/// <summary>What is known of a version's checks. The findings are not in it: they are worked out from this and from the captions as they are.</summary>
/// <param name="Pictures">What was measured, by file name.</param>
/// <param name="IsComplete">The last run was not stopped.</param>
/// <param name="Fine">The fingerprints of the findings the user called fine.</param>
/// <param name="History">The oldest first.</param>
public sealed record CheckRecord(
    CheckSettings Settings, IReadOnlyDictionary<string, PictureMeasure> Pictures, IReadOnlyList<SamePair> Pairs, bool IsComplete,
    IReadOnlySet<string> Fine, IReadOnlyList<CheckedOnce> History)
{
    public static CheckRecord Empty { get; } =
        new(CheckSettings.Default, new Dictionary<string, PictureMeasure>(StringComparer.OrdinalIgnoreCase), [], false, new HashSet<string>(), []);

    /// <summary>Null: never checked.</summary>
    public CheckedOnce? Last => History.Count > 0 ? History[^1] : null;

    /// <summary>Whether both hold the same: each look at the folder reads the file again.</summary>
    public bool SaysTheSameAs(CheckRecord other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return ReferenceEquals(this, other) ||
               (Settings == other.Settings && IsComplete == other.IsComplete && Fine.SetEquals(other.Fine) && History.SequenceEqual(other.History) && Pairs.SequenceEqual(other.Pairs)
                && Pictures.Count == other.Pictures.Count && Pictures.All(p => other.Pictures.TryGetValue(p.Key, out var measure) && measure == p.Value));
    }

    /// <summary>The line of the check of that time says this now: its numbers were counted before it was over. Nothing changes when there is no such line.</summary>
    public CheckRecord WithLine(CheckedOnce line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return History.Any(h => h.AtUtc == line.AtUtc && h != line) ? this with { History = [.. History.Select(h => h.AtUtc == line.AtUtc ? line : h)] } : this;
    }

    /// <summary>This result of a run that could not be saved, put into what is kept by now. What the user has said is there, and a check that ended later counts more.</summary>
    public CheckRecord Into(CheckRecord kept)
    {
        ArgumentNullException.ThrowIfNull(kept);

        if (Last is not { } mine || kept.Last?.AtUtc >= mine.AtUtc) return kept;

        var result = this with { Settings = kept.Settings, Fine = kept.Fine, History = [.. kept.History, mine] };
        if (IsComplete) return result;

        // It was stopped: what it did not get to is known from the time before.
        var pictures = new Dictionary<string, PictureMeasure>(kept.Pictures, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, measure) in Pictures) pictures[name] = measure;
        return result with { Pictures = pictures, Pairs = [.. Pairs.Union(kept.Pairs.Where(p => IsTheSame(p.A) && IsTheSame(p.B)))] };

        bool IsTheSame(string name) => pictures.TryGetValue(name, out var now) && kept.Pictures.TryGetValue(name, out var then) && now == then;
    }
}

/// <param name="Problem">Why the file cannot be used, as a sentence; the record is then empty.</param>
/// <param name="IsUnread">Something is kept, and what it is cannot be told: the file is in use, or a newer Studio's. That is not the same as nothing.</param>
public sealed record CheckRead(CheckRecord Record, string? Problem, bool IsUnread = false);

/// <summary>
/// The check of a version (#139): <c>.studio-check.json</c> in its folder. It is Studio's own file. The old app knows nothing of it and leaves it alone, which is
/// why nothing of this is in <c>config.json</c>: that one it writes anew without what it does not know.
/// </summary>
public static class CheckFile
{
    public const string FileName = ".studio-check.json";

    private const int Format = 1, MostHistory = 20;

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly ConcurrentDictionary<string, object> Gates = new(StringComparer.OrdinalIgnoreCase);

    private enum FileState
    {
        Missing,
        Valid,
        Damaged,

        /// <summary>Not to be replaced: in use, or made by a newer Studio.</summary>
        Untouchable
    }

    public static CheckRead Read(string versionFolder)
    {
        var (state, record, problem) = Load(Path.Combine(versionFolder, FileName));
        return new CheckRead(record, problem, state == FileState.Untouchable);
    }

    /// <summary>
    /// Changes what is kept. The file is read again first, one change after the other, so nothing another change wrote is lost. A damaged file is set aside.
    /// Throws <see cref="DatasetFileException"/> and changes nothing when it cannot.
    /// </summary>
    /// <param name="change">Gives the same instance back when there is nothing to change.</param>
    public static CheckRecord Change(string versionFolder, Func<CheckRecord, CheckRecord> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        lock (Gates.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(versionFolder)), _ => new object()))
        {
            var path = Path.Combine(versionFolder, FileName);
            var (state, before, problem) = Load(path);
            if (state == FileState.Untouchable) throw new DatasetFileException(problem!);

            var after = change(before);
            if (ReferenceEquals(before, after)) return after;

            try
            {
                if (state == FileState.Damaged) File.Move(path, path + ".bad", overwrite: true);
                AtomicFile.WriteAllText(path, Write(after).ToJsonString(Indented));
                return after;
            }
            catch (Exception ex) when (AtomicFile.IsIo(ex))
            {
                throw new DatasetFileException($"The check could not be saved: {ex.Message}", ex);
            }
        }
    }

    /// <summary>A copied version is trained for the same thing, and what was fine there is fine here. What was measured is measured again.</summary>
    internal static void TakeAlong(string from, string to)
    {
        var known = Read(from).Record;
        if (known.Settings != CheckSettings.Default || known.Fine.Count > 0) Change(to, _ => CheckRecord.Empty with { Settings = known.Settings, Fine = known.Fine });
    }

    // ---------- to JSON ----------

    private static JsonObject Write(CheckRecord record)
    {
        var pictures = new JsonObject();
        foreach (var (name, m) in record.Pictures.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            pictures[name] = new JsonObject
            {
                ["length"] = m.Length, ["time"] = m.LastWriteUtc, ["state"] = m.State.ToString(), ["width"] = m.Width, ["height"] = m.Height, ["sharpness"] = m.Sharpness,
                ["grid"] = m.Grid, ["jpegQuality"] = m.JpegQuality, ["lightA"] = m.LightA, ["lightB"] = m.LightB, ["isEmpty"] = m.IsEmpty
            };
        }

        return new JsonObject
        {
            ["version"] = Format,
            ["settings"] = new JsonObject { ["kind"] = record.Settings.Kind?.ToString(), ["model"] = record.Settings.Model.ToString(), ["trigger"] = record.Settings.Trigger,
                ["belongs"] = BelongsOf(record.Settings) },
            ["isComplete"] = record.IsComplete,
            ["fine"] = new JsonArray([.. record.Fine.Order(StringComparer.Ordinal).Select(f => (JsonNode)f)]),
            ["history"] = new JsonArray([.. record.History.TakeLast(MostHistory).Select(h => new JsonObject
            {
                ["at"] = h.AtUtc, ["number"] = h.Number, ["fixes"] = h.Fixes, ["looks"] = h.Looks, ["notes"] = h.Notes, ["rating"] = h.Rating?.ToString()
            })]),
            ["pairs"] = new JsonArray([.. record.Pairs.Select(p => new JsonObject { ["a"] = p.A, ["b"] = p.B, ["how"] = p.How.ToString() })]),
            ["pictures"] = pictures
        };
    }

    private static JsonObject? BelongsOf(CheckSettings settings)
    {
        if (settings is { Clothing: null, Belongs: null }) return null;

        var json = new JsonObject();
        if (settings.Clothing is { } clothing) (json["clothing"], json["outfit"]) = (clothing.Belongs, clothing.Outfit);
        if (settings.Belongs is { } belongs) (json["of"], json["always"], json["mayChange"], json["thing"]) = (belongs.Kind.ToString(), Names(belongs.Always), Names(belongs.MayChange), belongs.Thing);
        return json;
    }

    // ---------- from JSON: what one entry holds wrong costs that entry alone ----------

    private static (FileState State, CheckRecord Record, string? Problem) Load(string path)
    {
        try
        {
            JsonNode? json = null;
            var isThere = true;
            AtomicFile.Patiently(() =>
            {
                try
                {
                    json = AtomicFile.Parse(path, text => JsonNode.Parse(text));
                }
                catch (FileNotFoundException)
                {
                    // This alone is "no file". A folder that is not there may be one whose drive dropped out.
                    isThere = false;
                }
            });
            if (!isThere) return (FileState.Missing, CheckRecord.Empty, null);
            if (json is not JsonObject root)
                return (FileState.Damaged, CheckRecord.Empty, "What was kept of the last check is damaged, so it counts as not checked.");
            if (Number(root["version"]) > Format)
                return (FileState.Untouchable, CheckRecord.Empty, "The last check of this version was saved by a newer Studio, so this one can neither show nor replace it.");

            return (FileState.Valid, new CheckRecord(
                SettingsOf(root["settings"] as JsonObject),
                (root["pictures"] as JsonObject ?? []).Select(p => (p.Key, Measure: MeasureOf(p.Value as JsonObject))).Where(p => p.Measure is not null)
                    .ToDictionary(p => p.Key, p => p.Measure!, StringComparer.OrdinalIgnoreCase),
                [.. Items(root["pairs"]).Select(PairOf).OfType<SamePair>()],
                Value<bool>(root["isComplete"]) ?? false,
                (root["fine"] as JsonArray ?? []).Select(Text).OfType<string>().ToHashSet(StringComparer.Ordinal),
                [.. Items(root["history"]).Select(OnceOf).OfType<CheckedOnce>()]), null);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // ArgumentException: a name twice, or half a character.
            return (FileState.Damaged, CheckRecord.Empty, "What was kept of the last check is damaged, so it counts as not checked.");
        }
        catch (Exception ex) when (AtomicFile.IsIo(ex))
        {
            return (FileState.Untouchable, CheckRecord.Empty, $"What was kept of the last check cannot be read: {ex.Message}");
        }
    }

    private static CheckSettings SettingsOf(JsonObject? json) => json is null
        ? CheckSettings.Default
        : new CheckSettings(Word<LoraKind>(json["kind"]), Word<TrainingModel>(json["model"]) ?? CheckSettings.Default.Model, Text(json["trigger"]), ClothingOf(json["belongs"] as JsonObject), AlwaysOf(json["belongs"] as JsonObject));

    private static ClothingAnswer? ClothingOf(JsonObject? json) => Value<bool>(json?["clothing"]) is { } belongs && Text(json?["outfit"]) is { } outfit ? new ClothingAnswer(belongs, outfit) : null;

    // None of them is an answer as well.
    private static Belonging? AlwaysOf(JsonObject? json) => json?["always"] is JsonArray always && Word<LoraKind>(json["of"]) is { } kind
        ? new Belonging(kind, Traits(always), Text(json["thing"]), Traits(json["mayChange"] as JsonArray))
        : null;

    private static PictureMeasure? MeasureOf(JsonObject? json) =>
        json is not null && Value<long>(json["length"]) is { } length && Time(json["time"]) is { } time && Word<MeasureState>(json["state"]) is { } state
        && Number(json["width"]) is { } width && Number(json["height"]) is { } height && Value<double>(json["grid"]) is { } grid
        && Value<double>(json["lightA"]) is { } a && Value<double>(json["lightB"]) is { } b && Value<bool>(json["isEmpty"]) is { } isEmpty
            ? new PictureMeasure(length, time, state, width, height, Value<double>(json["sharpness"]), grid, Number(json["jpegQuality"]), a, b, isEmpty)
            : null;

    private static SamePair? PairOf(JsonObject json) =>
        Text(json["a"]) is { } a && Text(json["b"]) is { } b && Word<SameHow>(json["how"]) is { } how ? new SamePair(a, b, how) : null;

    private static CheckedOnce? OnceOf(JsonObject json) => Time(json["at"]) is { } at
        ? new CheckedOnce(at, Number(json["number"]), Number(json["fixes"]) ?? 0, Number(json["looks"]) ?? 0, Number(json["notes"]) ?? 0, Word<DatasetLevel>(json["rating"]))
        : null;

    private static IEnumerable<JsonObject> Items(JsonNode? node) => (node as JsonArray ?? []).OfType<JsonObject>();

    private static T? Value<T>(JsonNode? node) where T : struct => node is JsonValue value && value.TryGetValue<T>(out var result) ? result : null;

    private static int? Number(JsonNode? node) => Value<int>(node);

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static T? Word<T>(JsonNode? node) where T : struct, Enum =>
        Text(node) is { } word && Enum.TryParse<T>(word, out var value) && Enum.IsDefined(value) ? value : null;

    private static DateTime? Time(JsonNode? node) =>
        DateTime.TryParse(Text(node), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private static JsonArray Names(SetTraits traits) => new([.. Enum.GetValues<SetTraits>().Where(t => t != SetTraits.None && traits.HasFlag(t)).Select(t => (JsonNode)t.ToString())]);

    private static SetTraits Traits(JsonArray? names) => (names ?? []).Select(Word<SetTraits>).Aggregate(SetTraits.None, (all, t) => all | (t ?? SetTraits.None));
}
