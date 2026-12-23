using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Logging;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>The second net of the log's redactor (#99, review round 2): what looks like a key by its name goes whole, and nothing else goes.</summary>
public class LogSecretPatternsTests(ITestOutputHelper output)
{
    private static readonly string[] Names =
    [
        "token", "access_token", "refresh_token", "id_token", "api_key", "apikey", "api-key", "x-api-key", "authorization", "electronAuthToken",
        "signature", "sig", "x-amz-signature", "x-amz-security-token"
    ];

    // Every value begins with S3CR3T and ends with TAIL9: neither may be left, so neither a quote that is overlooked nor one that is taken too early passes.
    private const string Head = "S3CR3T", Tail = "TAIL9";
    private static readonly string[] Bare = [$"{Head}{Tail}", $"{Head}.a/b+c-d_e~{Tail}==", $"{Head}:x(y)[z]{{w}}%2B|{Tail}"];
    private static readonly string[] Quoted = [.. Bare, $"{Head} with blanks, commas; & a # {Tail}", $"{Head}?token=x&key=y {Tail}"];

    // What stands before and after, among it all that led the older patterns astray: a name with a colon, another name, a quote, a bracket.
    private static readonly string[] Before =
    [
        "", " ", "a ", "Invalid API key: ", "Invalid 'API key': ", "token: ", "sig:", "Key: ", "token = ", "token=", "sig==", "api_key=x ", "api_key=x&", "monkey: ", "mytoken=",
        "\"", "'", "say \"it\" ", "it's ", "(", "[", "{", "{ ", "a=1&", "a=1, ", "a=1; ", "?", "&", "/", "--", "Bearer ", "ApiKey ", "\"token\": ", "\"token\":null,", "line\n", "line\r\n", "\\", "C:\\", "%26 "
    ];
    private static readonly string[] After = ["", " ", " end", "\nnext", "\r\nnext", "&a=1", ", a=1", "; a=1", ")", "]", "}", "\"", "'", " token", " key=1", "\\n", "."];

    // Every name as it is listed, in capitals, and with a capital. All three with every surrounding are 8,923,980 texts, with nothing left (review
    // round 2); a run has a third of them, another spelling for each name.
    private static IEnumerable<string> Cases(string name) => [(name.Sum(c => c) % 3) switch
    {
        0 => name,
        1 => name.ToUpperInvariant(),
        _ => char.ToUpperInvariant(name[0]) + name[1..]
    }];

    private static IEnumerable<string> Assignments()
    {
        foreach (var name in Names.SelectMany(Cases))
        {
            // A name nobody knows, as the value of one that counts: its quotes are part of that value.
            foreach (var value in Quoted) yield return $"sig=my{name}=\"{value}\"";
            foreach (var value in Quoted) yield return $"Bearer my{name}='{value}'";

            foreach (var sign in new[] { "=", " = ", "= ", " =", "\t=\t", "==" })
            {
                foreach (var value in Bare) yield return name + sign + value;
                foreach (var scheme in new[] { "Bearer ", "ApiKey ", "Basic ", "basic ", "bearer  " }) yield return name + sign + scheme + Bare[1];
                foreach (var quote in new[] { "\"", "'" })
                {
                    foreach (var value in Quoted)
                    {
                        yield return name + sign + quote + value + quote;
                        yield return name + sign + quote + "Bearer " + value + quote;
                    }

                    // The quote's own sign in the value, and one of a JSON text around it all.
                    yield return name + sign + quote + Head + "\\" + quote + Tail + quote;
                    yield return name + sign + "\\" + quote + Quoted[3] + "\\" + quote;
                    yield return name + sign + "\\" + quote + Head + "\\\\\\" + quote + " " + Tail + "\\" + quote;
                }

                yield return name + sign + "\\u0022" + Quoted[3] + "\\u0022";
            }
        }
    }

    private static IEnumerable<string> InAddresses()
    {
        foreach (var name in Names.Append("key").SelectMany(Cases))
        {
            foreach (var value in new[] { Bare[0], $"{Head}.a%2Bb,c;d:e(f)-_~{Tail}%3D" })
            {
                foreach (var start in new[] { "?", "?a=1&", "?a=1&amp;", "?a=1\\u0026" })
                    yield return $"https://x.test/f{start}{name}={value}";

                // A second name in the value: it ends earlier, and the first one's value goes to its own end all the same.
                yield return $"https://x.test/f?sig=a:{name}=b,{value}&c=1";
                yield return $"https://a.test/?next=https%3A%2F%2Fb.test%2F%3Fa%3D1%26{name}%3D{value}%26b%3D2";
                yield return $"https://a.test/?next=https%3a%2f%2fb.test%2f%3f{name}%3d{value}";
            }
        }
    }

    private static IEnumerable<string> InJson()
    {
        foreach (var name in Names.SelectMany(Cases))
        {
            foreach (var value in Quoted.Append($"{Head} \" ' \\ \\\" ä\u2028 {Tail}\\"))
            {
                var one = new JsonObject { [name] = value, ["b"] = 1 };
                foreach (var how in new[] { new JsonSerializerOptions(), new JsonSerializerOptions { WriteIndented = true }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping } })
                {
                    // The text itself, then as a string in another JSON text, and once more.
                    var text = one.ToJsonString(how);
                    yield return text;
                    text = new JsonObject { ["inner"] = text }.ToJsonString(how);
                    yield return text;
                    yield return new JsonObject { ["outer"] = text }.ToJsonString(how);
                }
            }

            foreach (var sign in new[] { ":", " : ", ":  ", ":[", ": [ ", "=" })
            {
                yield return $"{{\"{name}\"{sign}\"{Quoted[3]}\"";
                yield return $"{{'{name}'{sign}'{Quoted[3]}'";
                yield return $"{{\\\"{name}\\\"{sign}\\\"{Quoted[3]}\\\"";
                yield return $"{{\\u0022{name}\\u0022{sign}\\u0022{Quoted[3]}\\u0022";
            }
        }
    }

    private static IEnumerable<string> InHeaders()
    {
        foreach (var name in new[] { "authorization", "x-api-key" }.SelectMany(Cases).Append("X-Api-Key"))
        {
            foreach (var sign in new[] { ":", ": ", " : ", ":\t" })
            {
                foreach (var value in Quoted) yield return name + sign + value;
                foreach (var scheme in new[] { "Bearer ", "Digest ", "basic " }) yield return name + sign + scheme + Quoted[3];
            }
        }

        foreach (var scheme in new[] { "Bearer", "bearer", "BEARER", "ApiKey", "apikey", "Basic" })
        {
            foreach (var blank in new[] { " ", "  ", "\t" })
            {
                foreach (var value in Bare) yield return scheme + blank + value;
                yield return scheme + blank + "\"" + Quoted[3] + "\"";
                yield return scheme + blank + "'" + Quoted[3] + "'";
            }
        }
    }

    public static TheoryData<string> Forms => ["assignments", "addresses", "json", "headers"];

    // The proof in place of examples: every form with every surrounding.
    [Theory]
    [MemberData(nameof(Forms))]
    public void WhatStandsBehindAName_NeverSurvives(string form)
    {
        var forms = form switch { "assignments" => Assignments(), "addresses" => InAddresses(), "json" => InJson(), _ => InHeaders() };
        var built = 0;
        var left = new System.Collections.Concurrent.ConcurrentQueue<string>();
        // Not every core: other tests of this run save files at the same time, and give up after a few tries.
        Parallel.ForEach(forms, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) }, core =>
        {
            foreach (var before in Before)
            {
                foreach (var after in After)
                {
                    Interlocked.Increment(ref built);
                    var text = before + core + after;
                    var redacted = LogSecretPatterns.Redact(text);
                    if (redacted.Contains(Head, StringComparison.Ordinal) || redacted.Contains(Tail, StringComparison.Ordinal)) left.Enqueue($"{text}   ->   {redacted}");
                }
            }
        });

        output.WriteLine($"{built:N0} texts, {left.Count} with something left");
        foreach (var one in left.Take(40)) output.WriteLine(one.ReplaceLineEndings("⏎"));
        left.Should().BeEmpty();
    }

    // And exactly that goes: what stands around it stays, a quoted value goes with its quotes, JSON keeps its shape.
    [Theory]
    [InlineData("Invalid API key: token=\"S3CR3T\"", "Invalid API key: token=***")]
    [InlineData("Invalid API key: token='S3CR3T' given", "Invalid API key: token=*** given")]
    [InlineData("https://civitai.com/api/download/1?type=Model&token=S3CR3T&format=x", "https://civitai.com/api/download/1?type=Model&token=***&format=x")]
    [InlineData("https://x.test/f?key=S3CR3T#part", "https://x.test/f?key=***#part")]
    [InlineData("https://x.test/f?X-Amz-Date=1&X-Amz-Security-Token=S3CR3T&X-Amz-Signature=S3CR3T", "https://x.test/f?X-Amz-Date=1&X-Amz-Security-Token=***&X-Amz-Signature=***")]
    [InlineData("https://x.test/f?sv=1&sig=S3CR3T%3D&se=2", "https://x.test/f?sv=1&sig=***&se=2")]
    [InlineData("https://a.test/?next=https%3A%2F%2Fb.test%3Ftoken%3DS3CR3T%26a%3D1&b=2", "https://a.test/?next=https%3A%2F%2Fb.test%3Ftoken%3D***%26a%3D1&b=2")]
    [InlineData("Studio.exe /electronPort=8000 /electronAuthToken=S3CR3T /x", "Studio.exe /electronPort=8000 /electronAuthToken=*** /x")]
    [InlineData("tool --api-key=S3CR3T --size=2", "tool --api-key=*** --size=2")]
    [InlineData("api_key = S3CR3T, size = 2", "api_key = ***, size = 2")]
    [InlineData("token=\"S3CR3T and no end\nnext", "token=***\nnext")]
    [InlineData("token=token=\"S3CR3T\" end", "token=token=*** end")]
    [InlineData("{\"token\":\"S3CR3T\",\"a\":1}", "{\"token\":\"***\",\"a\":1}")]
    [InlineData("{\"api_key\": \"S3CR3T \\\" and more\", \"a\": 1}", "{\"api_key\": \"***\", \"a\": 1}")]
    [InlineData("{\"text\":\"{\\u0022token\\u0022:\\u0022S3CR3T\\u0022,\\u0022a\\u0022:1}\"}", "{\"text\":\"{\\u0022token\\u0022:\\u0022***\\u0022,\\u0022a\\u0022:1}\"}")]
    [InlineData("{\"Authorization\":[\"Bearer S3CR3T\"],\"a\":1}", "{\"Authorization\":[\"***\"],\"a\":1}")]
    [InlineData("Authorization: Bearer S3CR3T and more\nHost: x", "Authorization: ***\nHost: x")]
    [InlineData("X-Api-Key: S3CR3T", "X-Api-Key: ***")]
    [InlineData("sent with Bearer S3CR3T yesterday", "sent with Bearer *** yesterday")]
    [InlineData("Authorization=Bearer S3CR3T end", "Authorization=Bearer *** end")]
    [InlineData("Authorization=basic S3CR3T end", "Authorization=*** end")]
    [InlineData("two: token=S3CR3T, sig=S3CR3T.", "two: token=***, sig=***")]
    public void WhatGoes_IsTheValueAlone(string text, string expected) => LogSecretPatterns.Redact(text).Should().Be(expected);

    // What a fault is found by. The first five are the reviewer's.
    [Theory]
    [InlineData(@"An item with the same key has already been added. Key: E:\Loras\style.safetensors")]
    [InlineData("Could not load file or assembly 'SkiaSharp, Version=4.159.0.0, Culture=neutral, PublicKeyToken=0738eb9f132ed756'.")]
    [InlineData("{\"key\":\"Textures\",\"id\":5}")]
    [InlineData("monkey: a small one, design: flat, config: none, trigger token: sks woman, sig: x")]
    [InlineData(@"The file E:\Loras\key: old\token\sig.png could not be read")]
    [InlineData("He said \"the token\" and token: \"sks\" is a word, key: 'x', api_key: x")]
    [InlineData("{\"token\":null,\"sig\":5,\"signature\":\"\",\"tokens\":[\"a\",\"b\"]}")]
    [InlineData("https://x.test/f?keyword=cat&monkey=1&design=flat&page_token_count=2&tokens=75")]
    [InlineData("design=flat; assign = 3; max_tokens=75; csrf-token-name=a; key=value; Key = 5")]
    [InlineData("page-token=5, my-sig=2, trigger_token=sks, X-Auth-Token: a name of its own")]
    [InlineData("The significant signatures of the tokens, a basic model and a bearer")]
    [InlineData(@"C:\Users\somebody\pictures\token=")]
    [InlineData("3 pictures could not be read")]
    [InlineData("A key is needed for this download.")]
    [InlineData("""
        System.IO.IOException: The process cannot access the file 'E:\Datasets\sig\V1\key.png' because it is being used by another process.
           at DiffusionNexus.Studio.Core.Settings.ApiKeys.GetAsync(ApiKeyKind kind, CancellationToken ct) in E:\Repos\Studio\ApiKeys.cs:line 92
           at System.Collections.Generic.Dictionary`2.TryInsert(TKey key, TValue value, InsertionBehavior behavior)
           at Microsoft.AspNetCore.Antiforgery.DefaultAntiforgeryTokenStore.GetRequestTokensAsync(HttpContext httpContext)
        """)]
    public void OrdinaryText_StaysAsItIs(string text) => LogSecretPatterns.Redact(text).Should().Be(text);

    [Fact]
    public void Json_StaysJson_WhateverIsHiddenInIt()
    {
        foreach (var text in InJson().Where(t => t.EndsWith('}')))
        {
            var redacted = LogSecretPatterns.Redact(text);
            var parse = () => JsonNode.Parse(redacted);
            parse.Should().NotThrow(text);

            // The texts in it as well.
            for (var node = parse()!.AsObject(); node.First() is { Key: "inner" or "outer" } nested;)
                node = JsonNode.Parse(nested.Value!.GetValue<string>())!.AsObject();
        }
    }

    [Fact]
    public void WhatWasHidden_IsLeftAloneTheSecondTime()
    {
        foreach (var text in Assignments().Concat(InAddresses()).Concat(InJson()).Concat(InHeaders()))
        {
            var once = LogSecretPatterns.Redact(text);
            LogSecretPatterns.Redact(once).Should().Be(once);
        }
    }

    public static TheoryData<string, string> Hostile => new()
    {
        { "", "a" }, { "", "token" }, { "", "token=" }, { "", "token=\"" }, { "", "token=basic " }, { "", "key " }, { "token", " " }, { "token=\"", "a\\" }, { "\"token\":\"", "\\\"" },
        { "token='", "\\" }, { "token=\\\"", "a" }, { "", "token\"" }, { "", "\"token\"" }, { "", "\"token\":" }, { "", "Authorization " }, { "", "Authorization:" }, { "", "Bearer " }, { "", "Bearer" },
        { "", "api_key \t" }, { "", "sig=:" }, { "?key=", "%2b" }, { "", "?key=" }, { "", "\\" }, { "", "\\u0022" }, { "", "\\u0022token" }, { "", "&token=x=\"" }, { "", "x-" }
    };

    // Texts a pattern that goes back and forth takes minutes for, or a search that calls itself the whole stack. Each about 2 million characters.
    [Theory]
    [MemberData(nameof(Hostile))]
    public void ALongText_TakesNoTime(string first, string again)
    {
        var text = new StringBuilder(first).Insert(first.Length, again, 2_000_000 / again.Length).Append("\n token=s3cr3t").ToString();
        LogSecretPatterns.Redact("token=warm-up");
        var clock = Stopwatch.StartNew();

        var redacted = LogSecretPatterns.Redact(text);

        output.WriteLine($"{clock.ElapsedMilliseconds} ms");
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
        redacted.Should().EndWith("\n token=***");
    }
}
