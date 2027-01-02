using System.Globalization;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>What was found of a version, and what of its captions was compared with the pictures.</summary>
/// <param name="Findings">The heaviest first, then by name.</param>
/// <param name="Captions">One for each caption that was held against the pictures (#141). Empty: none was.</param>
/// <param name="Variety">What repeats in the pictures (#199).</param>
/// <param name="Belongs">What has to be the same in all of them, and whether it is (#215).</param>
public sealed record CheckJudgement(IReadOnlyList<CheckFinding> Findings, IReadOnlyList<CaptionJudgement> Captions, VarietyReport Variety, BelongsReport Belongs);

/// <summary>
/// What is wrong with a version of a dataset (#139), from what was measured of its pictures and from its captions as they are now. Works on plain data and reads
/// nothing, so an edited caption is judged again at once. The limits and what they were tried on are in the design
/// (<c>docs/superpowers/specs/2026-12-30-dataset-pre-check-design.md</c>).
/// </summary>
public static class CheckRules
{
    public const double LeastSharpness = 0.33;
    public const double JpegNoteGrid = 1.05, JpegLookGrid = 1.10;
    public const int JpegNoteQuality = 78, JpegLookQuality = 55;
    public const int LeastPictures = 10;
    public const int MostWords = 60;

    private const double LeastCast = 25, CastAgainstSpread = 5;
    private const double LeastShareOfPixels = 0.64;
    private const double LeastRepeated = 0.6;

    /// <summary>The side the model trains with.</summary>
    public static int SideOf(TrainingModel model) => model == TrainingModel.Sd15 ? 512 : 1024;

    /// <param name="pictures">Every picture that is to be checked. The ones that were not measured, or that move, are left out here.</param>
    /// <param name="pairs">What is the same picture twice.</param>
    /// <param name="settings">The user's.</param>
    /// <param name="kind">What the LoRA learns: the user's choice, or else what is proposed.</param>
    /// <returns>The heaviest first, then by name.</returns>
    public static IReadOnlyList<CheckFinding> Judge(IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<SamePair> pairs, CheckSettings settings, LoraKind kind) =>
        JudgeAll(pictures, pairs, settings, kind, scores: null).Findings;

    /// <summary>The same, with what the tagger sees in the pictures.</summary>
    /// <param name="scores">Null: nobody has asked the tagger, so nothing is said of what is in the pictures.</param>
    public static CheckJudgement JudgeAll(IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<SamePair> pairs, CheckSettings settings, LoraKind kind, WordScores? scores)
    {
        ArgumentNullException.ThrowIfNull(pictures);
        ArgumentNullException.ThrowIfNull(pairs);
        ArgumentNullException.ThrowIfNull(settings);

        var judged = pictures.Where(p => p.IsJudged).ToList();
        List<CheckFinding> findings = [.. Looks(judged, settings.Model), .. Twice(judged, pairs), .. Captions(judged, settings)];

        IReadOnlyList<CaptionJudgement> compared = [];
        var (variety, belongs) = (VarietyReport.None, BelongsReport.None);
        if (scores is { Count: > 0 })
        {
            compared = CaptionMatch.Judge(judged, scores, pairs, settings.Trigger?.Trim());
            variety = VarietyRules.Judge(judged, scores, kind, settings.Clothing);
            belongs = BelongsRules.Judge(judged, scores, kind, settings, variety);
            findings.AddRange(Repeats(variety));
            findings.AddRange(Differ(judged, belongs));
            findings.AddRange(Seen([.. judged.Where(p => scores.Has(p.Name))], settings.Trigger?.Trim(), compared, scores));
        }

        if (judged.Count is > 0 and < LeastPictures) findings.Add(About(CheckKind.FewPictures, CheckWeight.Note, "", [], new CheckFacts(Count: judged.Count)));

        return new CheckJudgement(
            [.. findings.OrderByDescending(f => f.Weight).ThenByDescending(f => f.IsAboutSet).ThenBy(f => f.Pictures.FirstOrDefault(), StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Kind)],
            compared, variety, belongs);
    }

    // ---------- how the pictures look ----------

    private static IEnumerable<CheckFinding> Looks(List<CheckedPicture> pictures, TrainingModel model)
    {
        var side = SideOf(model);
        var casts = Casts(pictures);
        foreach (var picture in pictures)
        {
            var m = picture.Measure!;
            if (m.State == MeasureState.Unreadable)
            {
                yield return Of(CheckKind.Unreadable, CheckWeight.Fix);
                continue;
            }

            var size = new CheckFacts(m.Width, m.Height, side);
            if ((double)m.Width * m.Height < LeastShareOfPixels * side * side) yield return Of(CheckKind.TooSmall, CheckWeight.Look, size, side.ToString(CultureInfo.InvariantCulture));
            if (Math.Max(m.Width, m.Height) > 2 * Math.Min(m.Width, m.Height)) yield return Of(CheckKind.ExtremeShape, CheckWeight.Note, size);

            // The rest would only say again that there is nothing in it.
            if (m.IsEmpty)
            {
                yield return Of(CheckKind.Empty, CheckWeight.Look);
                continue;
            }

            if (m.Sharpness < LeastSharpness) yield return Of(CheckKind.Soft, CheckWeight.Look);
            if (m.Grid > JpegLookGrid || m.JpegQuality <= JpegLookQuality) yield return Of(CheckKind.JpegDamage, CheckWeight.Look, new CheckFacts(Count: m.JpegQuality));
            else if (m.Grid > JpegNoteGrid || m.JpegQuality <= JpegNoteQuality) yield return Of(CheckKind.JpegDamage, CheckWeight.Note, new CheckFacts(Count: m.JpegQuality));
            if (casts.TryGetValue(picture, out var colour)) yield return Of(CheckKind.ColourCast, CheckWeight.Look, new CheckFacts(Word: colour));

            CheckFinding Of(CheckKind kind, CheckWeight weight, CheckFacts? facts = null, string more = "") =>
                new(kind, weight, [picture.Name], IsAboutSet: false, $"{Identity(picture)}|{more}", facts ?? new CheckFacts());
        }
    }

    // Against the set's own light: a set that is orange throughout is a style, and in a colourful one it takes more to stand out.
    private static Dictionary<CheckedPicture, string> Casts(List<CheckedPicture> pictures)
    {
        var lit = pictures.Where(p => p.Measure is { State: MeasureState.Measured, IsEmpty: false }).ToList();
        if (lit.Count < LeastPictures) return [];

        double a = Middle(lit.Select(p => p.Measure!.LightA)), b = Middle(lit.Select(p => p.Measure!.LightB));
        var limit = Math.Max(LeastCast, CastAgainstSpread * Middle(lit.Select(Distance)));
        return lit.Where(p => Distance(p) > limit).ToDictionary(p => p, p => ColourOf(p.Measure!.LightA - a, p.Measure.LightB - b));

        double Distance(CheckedPicture p) => double.Hypot(p.Measure!.LightA - a, p.Measure.LightB - b);
    }

    private static double Middle(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    private static string ColourOf(double a, double b)
    {
        const double Half = 0.7071;
        (string Name, double A, double B)[] colours =
        [
            ("red", 1, 0), ("orange", Half, -Half), ("yellow", 0, -1), ("green", -Half, -Half), ("turquoise", -1, 0), ("blue", -Half, Half), ("blue", 0, 1), ("pink", Half, Half)
        ];
        return colours.MaxBy(c => c.A * a + c.B * b).Name;
    }

    // ---------- what repeats ----------

    // Only what keeps the set where it is: when the distance is always the same, that the light is nearly so can wait.
    private static IEnumerable<CheckFinding> Repeats(VarietyReport variety) =>
        from axis in variety.Axes
        let top = axis.Top
        where axis is { Level: <= DatasetLevel.Fair, IsAsked: false } && axis.Level == variety.Level && top is not null && top.Pictures.Count >= LeastRepeated * axis.Total
        select About(CheckKind.Repeats, CheckWeight.Look, $"{axis.Aspect}|{top.Key}", [], new CheckFacts(Word: top.Key, Count: top.Pictures.Count, Of: axis.Total, Aspect: axis.Aspect, Missing: axis.Missing));

    // ---------- what does not belong ----------

    private static IEnumerable<CheckFinding> Differ(List<CheckedPicture> pictures, BelongsReport belongs)
    {
        var byName = pictures.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var trait in belongs.Traits.Where(t => t.State is BelongsState.Differs or BelongsState.DiffersMuch))
        {
            var top = trait.Top!;
            var facts = new CheckFacts(Word: trait.Word, Count: top.Pictures.Count, Of: trait.Known, Trait: trait.Trait, Says: [top.Key]);
            if (trait.State == BelongsState.DiffersMuch)
            {
                yield return About(CheckKind.DiffersMuch, trait.IsJudged ? CheckWeight.Look : CheckWeight.Note, $"{trait.Trait}|{trait.Word}|{top.Key}", [], facts with { Count = trait.Differ.Count });
                continue;
            }

            foreach (var picture in trait.Differ)
            {
                var here = trait.Values.First(v => v.Pictures.Contains(picture)).Key;
                yield return new CheckFinding(CheckKind.Differs, CheckWeight.Look, [picture], IsAboutSet: false, $"{Identity(byName[picture])}|{trait.Trait}|{trait.Word}|{top.Key}|{here}", facts with { Sees = [here] });
            }
        }
    }

    // ---------- what the tagger sees ----------

    private static IEnumerable<CheckFinding> Seen(List<CheckedPicture> pictures, string? trigger, IReadOnlyList<CaptionJudgement> compared, WordScores scores)
    {
        var doubted = compared.Where(c => c.Fit is CaptionFit.Doubtful or CaptionFit.Wrong).ToDictionary(c => c.Picture, StringComparer.OrdinalIgnoreCase);
        foreach (var picture in pictures)
        {
            var isCaption = CaptionMatch.IsCaption(picture.Caption, trigger);

            // A caption of another picture has other colours as well: that is one thing to say.
            if (doubted.TryGetValue(picture.Name, out var doubt))
                yield return Of(CheckKind.WrongCaption, doubt.Fit == CaptionFit.Wrong ? CheckWeight.Look : CheckWeight.Note, new CheckFacts(Says: doubt.Says, Sees: doubt.Sees));
            else if (isCaption && PictureWords.WrongColour(picture.Name, picture.Caption!, scores) is var (says, sees))
                yield return Of(CheckKind.WrongColour, CheckWeight.Note, new CheckFacts(Says: [says], Sees: [sees]));

            if (picture.Caption is not null && PictureWords.WritingIn(picture.Name, picture.Caption, scores) is { } writing) yield return Of(CheckKind.Writing, CheckWeight.Note, new CheckFacts(Word: writing));

            CheckFinding Of(CheckKind kind, CheckWeight weight, CheckFacts facts) => new(kind, weight, [picture.Name], IsAboutSet: false, $"{Identity(picture)}|{picture.Caption}", facts);
        }

        // One caption for all of them says nothing of any picture, and that is a finding of its own.
        var captions = pictures.Where(p => CaptionMatch.IsCaption(p.Caption, trigger)).ToList();
        if (pictures.Count < LeastPictures || captions.Select(p => CaptionRules.Plain(p.Caption!)).Distinct().Count() < 2) yield break;

        var shared = PictureWords.SharedBy(pictures, captions, scores);
        if (shared.Count > 0) yield return About(CheckKind.Shared, CheckWeight.Note, string.Join('|', shared.Select(s => s.Word).Order(StringComparer.Ordinal)), [], new CheckFacts(Shared: shared, Of: pictures.Count));
    }

    // ---------- the same picture twice ----------

    // Pictures that are the same as one picture are the same: one finding with all of them.
    private static IEnumerable<CheckFinding> Twice(List<CheckedPicture> pictures, IReadOnlyList<SamePair> pairs)
    {
        var byName = pictures.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var there = pairs.Where(p => byName.ContainsKey(p.A) && byName.ContainsKey(p.B)).ToList();

        // Each picture points to another one of its group, and the last one to itself. There can be a pair of each with each.
        var next = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in there) next[LastOf(pair.A)] = LastOf(pair.B);
        var hows = there.GroupBy(p => LastOf(p.A), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Select(p => p.How).Distinct().ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var group in pictures.Where(p => next.ContainsKey(p.Name)).GroupBy(p => LastOf(p.Name), StringComparer.OrdinalIgnoreCase))
        {
            var (same, how) = (group.ToList(), hows[group.Key]);

            // A close-up that is cut out of a picture is a way to get one: that is told, and no fault.
            yield return new CheckFinding(CheckKind.SamePicture, how is [SameHow.Crop] ? CheckWeight.Note : CheckWeight.Look, [.. same.Select(p => p.Name)], IsAboutSet: false, string.Join('|', same.Select(Identity)),
                new CheckFacts(Count: same.Count, How: how.Count == 1 ? how.Single() : SameHow.Picture,
                    CaptionsDiffer: same.Where(p => p.Caption is not null).Select(p => CaptionRules.Plain(p.Caption!)).Distinct().Count() > 1));
        }

        string LastOf(string name)
        {
            if (!next.TryGetValue(name, out var to)) return next[name] = name;

            // The way is made shorter for the next one that asks.
            while (next[to] != to) (next[name], name, to) = (next[to], to, next[to]);
            return to;
        }
    }

    // ---------- captions ----------

    private static IEnumerable<CheckFinding> Captions(List<CheckedPicture> pictures, CheckSettings settings)
    {
        var known = pictures.Where(p => p.Caption is not null).ToList();
        var written = known.Where(p => !string.IsNullOrWhiteSpace(p.Caption)).ToList();
        if (known.Count == 0) return [];
        if (written.Count == 0 && pictures.Count == known.Count) return [About(CheckKind.NoCaptions, CheckWeight.Look, "", [])];

        List<CheckFinding> findings = [.. known.Except(written).Select(p => Of(p, CheckKind.NoCaption, CheckWeight.Fix))];

        var trigger = settings.Trigger?.Trim();
        var refused = written.Where(p => CaptionRules.IsRefusal(p.Caption!, trigger)).ToList();
        findings.AddRange(refused.Select(p => Of(p, CheckKind.Refusal, CheckWeight.Fix)));

        // What the model said instead of a caption has no trigger word, no full stop and no style either: that is said with it.
        var captions = written.Except(refused).ToList();
        if (trigger is null)
        {
            if (CaptionRules.ProposedTrigger(captions.Select(p => p.Caption!)) is { } word)
                findings.Add(About(CheckKind.TriggerQuestion, CheckWeight.Note, word, [], new CheckFacts(Word: word)));
        }
        else if (trigger.Length > 0)
        {
            var times = captions.Select(p => (Picture: p, Times: CaptionRules.Count(p.Caption!, trigger))).ToList();

            // No fault (#201): AI-Toolkit puts it in front of every caption that lacks it, and so does Studio for Civitai.
            NoteAll(CheckKind.TriggerMissing, times.Where(t => t.Times == 0).Select(t => t.Picture), trigger);
            NoteAll(CheckKind.TriggerTwice, times.Where(t => t.Times > 1).Select(t => t.Picture), trigger);
        }

        NoteAll(CheckKind.Boilerplate, captions.Where(p => CaptionRules.IsBoilerplate(p.Caption!, trigger)));
        if (settings.Model != TrainingModel.Newer) NoteAll(CheckKind.LongCaptions, captions.Where(p => CaptionText.Words(p.Caption!) > MostWords));
        findings.AddRange(Same(captions, known.Count, trigger));

        var styles = captions.ToLookup(p => CaptionRules.StyleOf(p.Caption!));
        List<CheckedPicture> tags = [.. styles[CaptionStyle.Tags]], sentences = [.. styles[CaptionStyle.Sentences]];
        findings.AddRange(FewOf(tags, sentences).Select(p => Of(p, CheckKind.MixedStyle, CheckWeight.Note)));

        var open = sentences.Where(p => !CaptionRules.HasAnEnd(p.Caption!)).ToList();
        findings.AddRange(FewOf(open, [.. sentences.Except(open)]).Where(open.Contains).Select(p => Of(p, CheckKind.CutOff, CheckWeight.Note)));
        return findings;

        void NoteAll(CheckKind of, IEnumerable<CheckedPicture> which, string word = "")
        {
            string[] names = [.. which.Select(p => p.Name)];
            if (names.Length > 0) findings.Add(About(of, CheckWeight.Note, word, names, new CheckFacts(Word: word, Count: names.Length)));
        }

        static CheckFinding Of(CheckedPicture picture, CheckKind of, CheckWeight weight, string? word = null) =>
            new(of, weight, [picture.Name], IsAboutSet: false, $"{Identity(picture)}|{picture.Caption}|{word}", new CheckFacts(Word: word));
    }

    // The smaller side of two, when it is so small that it is not meant: at most a fifth of five or more.
    private static List<CheckedPicture> FewOf(List<CheckedPicture> a, List<CheckedPicture> b)
    {
        var few = a.Count <= b.Count ? a : b;
        return a.Count + b.Count >= 5 && few.Count * 5 <= a.Count + b.Count ? few : [];
    }

    private static IEnumerable<CheckFinding> Same(List<CheckedPicture> captions, int known, string? trigger)
    {
        foreach (var group in captions.GroupBy(p => CaptionRules.Plain(p.Caption!)))
        {
            // Pictures that differ only in their extension have one caption file between them: that is one caption.
            if (group.DistinctBy(p => DatasetFiles.BaseName(p.Name), StringComparer.OrdinalIgnoreCase).Count() < 2) continue;

            var text = group.First().Caption!.Trim();
            string[] names = [.. group.Select(p => p.Name)];

            // Some train a character with nothing but its word, and mean it: also when one of them has more.
            var isTrigger = string.Equals(text, trigger, StringComparison.OrdinalIgnoreCase);
            var isWord = isTrigger || CaptionText.Words(text) == 1;
            if (names.Length < (isWord ? captions.Count : known))
            {
                yield return new CheckFinding(CheckKind.SameCaption, isTrigger ? CheckWeight.Note : CheckWeight.Look, names, IsAboutSet: false,
                    string.Join('|', [.. group.Select(Identity), group.Key]), new CheckFacts(Word: isTrigger ? text : null, Count: names.Length));
                continue;
            }

            yield return About(CheckKind.SameCaptionOnAll, isWord ? CheckWeight.Note : CheckWeight.Look, group.Key, [], new CheckFacts(Word: isWord ? text : null, Count: names.Length));
        }
    }

    private static CheckFinding About(CheckKind kind, CheckWeight weight, string basis, IReadOnlyList<string> pictures, CheckFacts? facts = null) =>
        new(kind, weight, pictures, IsAboutSet: true, basis, facts ?? new CheckFacts());

    private static string Identity(CheckedPicture picture) =>
        string.Create(CultureInfo.InvariantCulture, $"{picture.Name.ToUpperInvariant()}|{picture.Length}|{picture.LastWriteUtc.Ticks}");
}
