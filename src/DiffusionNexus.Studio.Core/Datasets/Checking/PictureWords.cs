using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DiffusionNexus.Studio.Core.Datasets.Checking;

/// <summary>What the tagger's words say of a picture beside whether its caption fits (#141). The lists and limits were tried on real sets; the design has the numbers.</summary>
internal static partial class PictureWords
{
    private const double NotThatColour = 0.1, SurelyAnother = 0.6;
    private const double IsWriting = 0.5;
    private const double IsThere = 0.35, NearlyAll = 0.85, HardlySaid = 0.2;

    private const string ColourNames = "black|white|red|blue|green|yellow|brown|blonde?|pink|purple|gr[ea]y|orange|silver|aqua";
    private const string ThingNames = "hair|eyes|dress|shirt|skirt|jacket|gloves";


    // "A red hair ribbon" says nothing of the hair.
    private const string OnThem = @"(?:ribbon|bow|band|tie|clip|pin|ornament|accessor|flower|net|scrunchie|bobble|bead|shadow|liner|patch|lash|collar|button|cuff|pocket|sleeve)(?:s|y|ies)?\b";

    internal static readonly string[] Colours = ["black", "white", "red", "blue", "green", "yellow", "brown", "blonde", "pink", "purple", "grey", "orange", "silver", "aqua"];

    // What the tagger calls one of the two, people call the other.
    internal static readonly HashSet<(string, string)> MixedUp =
    [
        .. new[]
        {
            ("red", "brown"), ("red", "orange"), ("red", "pink"), ("brown", "black"), ("brown", "blonde"), ("brown", "orange"), ("brown", "grey"), ("blonde", "white"), ("blonde", "yellow"),
            ("blonde", "orange"), ("blonde", "silver"), ("white", "grey"), ("white", "silver"), ("grey", "silver"), ("grey", "black"), ("grey", "blue"), ("silver", "blue"), ("blue", "aqua"),
            ("green", "aqua"), ("blue", "purple"), ("pink", "purple"), ("blue", "black"), ("green", "brown")
        }.SelectMany(p => new[] { p, (p.Item2, p.Item1) })
    ];

    private static readonly string[] Writing =
    [
        "watermark", "sample_watermark", "signature", "artist_name", "web_address", "logo", "artist_logo", "copyright_name", "copyright_notice", "dated", "timestamp",
        "english_text", "chinese_text", "korean_text", "russian_text"
    ];

    // Of thousands of words, for each picture again.
    private static readonly ConditionalWeakTable<IReadOnlyList<string>, string[]> OfWriting = [];

    private static readonly string[] SaysWriting =
        ["text", "letter", "word", "writ", "watermark", "signature", "logo", "sign", "caption", "label", "number", "title", "read", "say", "name", "percent", "banner", "poster"];

    // Of each kind of thing only the one that is in most pictures is said.
    private static readonly (string Of, string[] Words, string[] Said)[] Shareable =
    [
        ("look", ["looking_at_viewer"], ["view", "camera", "look"]),
        ("background", ["white_background", "black_background", "grey_background", "simple_background"], ["background", "backdrop"]),
        ("place", ["indoors"], ["indoor", "room", "inside", "studio"]),
        ("place", ["outdoors"], ["outdoor", "outside"]),
        ("light", ["day"], ["day", "sun"]),
        ("light", ["night"], ["night"]),
        ("face", ["smile"], ["smil", "grin"]),
        ("mouth", ["closed_mouth"], ["mouth", "lip"]),
        ("mouth", ["open_mouth"], ["mouth"]),
        ("pose", ["standing"], ["stand"]),
        ("pose", ["sitting"], ["sit", "seat"]),
        ("part", ["upper_body"], ["upper", "waist", "bust", "portrait", "half"]),
        ("part", ["full_body"], ["full", "whole"]),
        ("part", ["cowboy_shot"], ["cowboy", "thigh", "knee", "medium", "three"]),
        ("part", ["portrait"], ["portrait", "face", "head", "close"]),
        ("side", ["from_side"], ["side", "profile"]),
        ("side", ["from_behind"], ["behind", "back"]),
        ("blur", ["blurry_background", "depth_of_field"], ["blur", "focus", "field", "bokeh"])
    ];

    /// <summary>A colour the caption gives a thing, and the one the tagger sees instead. Null: none.</summary>
    public static (string Says, string Sees)? WrongColour(string picture, string caption, WordScores scores)
    {
        var said = ColourOfThing().Matches(caption).Select(m => (Colour: Plain(m.Groups[1].Value), Thing: m.Groups[2].Value.ToLowerInvariant())).ToList();
        foreach (var (colour, thing) in said)
        {
            if (!(Of(colour, thing) < NotThatColour)) continue;

            var other = Colours.Where(c => c != colour).MaxBy(c => Of(c, thing) ?? 0)!;
            if (Of(other, thing) > SurelyAnother && !MixedUp.Contains((colour, other)) && !said.Contains((other, thing))) return ($"{colour} {thing}", $"{other} {thing}");
        }

        return null;

        double? Of(string colour, string thing) => scores.Of(picture, $"{colour}_{thing}");
        static string Plain(string colour) => colour.ToLowerInvariant() switch { "blond" => "blonde", "gray" => "grey", var c => c };
    }

    /// <summary>What the tagger calls the writing in the picture; null when there is none or the caption says it.</summary>
    public static string? WritingIn(string picture, string? caption, WordScores scores)
    {
        var word = OfWriting.GetValue(scores.Words, words => [.. words.Where(w => Writing.Contains(w) || w.EndsWith("_username", StringComparison.Ordinal))]).MaxBy(w => scores.Of(picture, w));
        return word is not null && scores.Of(picture, word) >= IsWriting && !Says(CaptionMatch.WordsOf(caption ?? ""), SaysWriting) ? word : null;
    }

    /// <summary>What nearly all of the pictures have in common and hardly any caption says, what most have first.</summary>
    public static List<SharedWord> SharedBy(IReadOnlyList<CheckedPicture> pictures, IReadOnlyList<CheckedPicture> captions, WordScores scores)
    {
        var said = captions.Select(p => CaptionMatch.WordsOf(p.Caption!)).ToList();
        return
        [
            .. Shareable
                .SelectMany(s => s.Words.Select(w => (s.Of, s.Said, Shared: new SharedWord(w, pictures.Count(p => scores.Of(p.Name, w) >= IsThere)))))
                .Where(s => s.Shared.Pictures >= NearlyAll * pictures.Count && said.Count(c => Says(c, s.Said)) <= HardlySaid * said.Count)
                .GroupBy(s => s.Of).Select(g => g.MaxBy(s => s.Shared.Pictures).Shared).OrderByDescending(s => s.Pictures)
        ];
    }

    private static bool Says(HashSet<string> words, string[] stems) => words.Any(w => stems.Any(s => w.StartsWith(s, StringComparison.Ordinal)));

    // Up to two words between them that say nothing of a colour or a thing: "long red wavy hair".
    [GeneratedRegex(
        $@"\b({ColourNames})\s+(?:(?!(?:{ColourNames}|{ThingNames}|and|with)\b)[a-z]+[ -]){{0,2}}({ThingNames})\b(?![ -]?(?:{OnThem}))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ColourOfThing();
}
