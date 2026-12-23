using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using DiffusionNexus.Studio.Core.Logging;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace DiffusionNexus.Studio.Core.Tests.Logging;

/// <summary>
/// The second net of the log's redactor (#99, rules of review round 3): what can only be a key goes whole, and ordinary text stays.
/// </summary>
public class LogSecretPatternsTests(ITestOutputHelper output)
{
    private static readonly string[] OnlySecrets =
    [
        "api_key", "apikey", "api-key", "apiKey", "ApiKey", "API_KEY", "x-api-key", "X-Api-Key", "xApiKey", "access_token", "accessToken", "access-token", "AccessToken", "ACCESS_TOKEN",
        "refresh_token", "refreshToken", "refresh-token", "id_token", "idToken", "IdToken", "client_secret", "clientSecret", "client-secret", "CLIENT_SECRET",
        "authorization", "Authorization", "AUTHORIZATION", "proxy-authorization", "Proxy-Authorization", "electronAuthToken", "electronauthtoken"
    ];

    private static readonly string[] WordsElsewhere =
    [
        "token", "Token", "TOKEN", "key", "Key", "sig", "Sig", "signature", "Signature", "x-amz-signature", "X-Amz-Signature", "X-Amz-Security-Token", "x-amz-security-token", "X-Amz-Credential", "password", "Password"
    ];

    // Every value begins with S3CR3T and ends with TAIL9: neither may be left, so neither a quote that is overlooked nor an end that is taken too early passes.
    private const string Head = "S3CR3T", Tail = "TAIL9";
    private const string Blanks = $"{Head} with blanks, commas; & a # \"more\" 'and' [so] {{on}} {Tail}";

    private static readonly string[] Values =
    [
        $"{Head}.a/b+c-d_e~{Tail}==", Blanks, $"\"{Head} {Tail}\"", $"'{Head} {Tail}'", $"\"{Head}\\\" {Tail}\"", $"\"{Head}\"\"{Tail}\"", $"\"\"{Head}\"\" {Tail}", $"\"\"\"{Head} {Tail}\"\"\"",
        $"`{Head} {Tail}`", $"“{Head} {Tail}”", $"b\"{Head} {Tail}\"", $"@\"{Head} {Tail}\"", $"$\"{Head} {Tail}\"", $"u'{Head} {Tail}'", $"[\"{Head}\", \"{Tail}\"]", $"(\"{Head} {Tail}\")", $"{{\"{Head} {Tail}\"}}",
        $"<{Head} {Tail}>", $"&quot;{Head} {Tail}&quot;", $"\\\"{Head} {Tail}\\\"", $"\\u0022{Head} {Tail}\\u0022", $"Bearer {Head} {Tail}", $"Digest {Head}, response={Tail}", $"Basic {Head}{Tail}", $"null {Head} {Tail}", $"5 {Head} {Tail}"
    ];

    // What stands before, among it the escapes of a JSON string right in front of the name, and what stands behind.
    private static readonly string[] Before =
    [
        "", "a ", "Invalid API key: ", "token: ", "token=", "sig=", "Key: ", "\"", "'", "it's \"so\" ", "(", "[", "{ ", "a=1&", "a=1; ", "?", "--", "/", "@", ".", "#", "line\r\n", "\\", "\u00a0",
        "{\"error\":\"first line\\n", "first\\r\\n", "\\t", "\\b", "\\f", "\\u0022", "\\u0027", "\\u003C", "\\\\n", "%26", "%3B%20", "my-", "Bearer "
    ];

    private static readonly string[] After = ["", " ", " end", "\nnext", "\r\nnext", "&a=1", ", \"a\": 1}", ")", "\"", "'", "\\n", "\\u0022}"];

    private static IEnumerable<string> Assignments()
    {
        foreach (var name in OnlySecrets)
        {
            foreach (var (open, close) in new[] { ("", ""), ("[\"", "\"]"), ("['", "']"), ("[ \"", "\" ]"), ("[\\\"", "\\\"]"), ("[\\u0022", "\\u0022]"), ("\"", "\"") })
            {
                foreach (var sign in new[] { "=", ":", "=>", " = ", ": ", " => ", "\t=\t", "\u00a0:\u00a0", "\u2003=\u200b", " : ", "==", ":=" })
                {
                    // A quoted name with a colon is JSON: below.
                    if (close == "\"" && sign.Trim('\t', ' ', '\u00a0') == ":") continue;
                    foreach (var value in Values) yield return open + name + close + sign + value;
                }
            }
        }
    }

    private static IEnumerable<string> InJson()
    {
        foreach (var name in OnlySecrets)
        {
            foreach (var value in new JsonNode[]
                {
                    Blanks, $"{Head}{Tail}", $"{Head} \" ' \\ \\\" ä\u2028 {Tail}\\", $"{Head}\\n{Tail}", new JsonArray($"{Head} ] }}", new JsonObject { ["a"] = Tail }), new JsonObject { ["value"] = $"{Head} }}", ["b"] = new JsonArray(Tail) }
                })
            {
                foreach (var how in new[] { new JsonSerializerOptions(), new JsonSerializerOptions { WriteIndented = true }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping } })
                {
                    // The text itself, then as a string in another JSON text, and once more.
                    var text = new JsonObject { [name] = value.DeepClone(), ["b"] = 1 }.ToJsonString(how);
                    yield return text;
                    text = new JsonObject { ["inner"] = text }.ToJsonString(how);
                    yield return text;
                    yield return new JsonObject { ["outer"] = text }.ToJsonString(how);
                }
            }

            // What only looks like JSON.
            foreach (var value in Values)
            {
                yield return $"\"{name}\": {value}";
                yield return $"'{name}':{value}";
                yield return $"\\\"{name}\\\" : {value}";
            }

            // A header or an assignment inside a JSON string.
            foreach (var line in new[] { $"\r\n{name}: {Blanks}", $"\n{name}={Head} {Tail}", $"\t{name} = '{Head} {Tail}'", $"'{name}={Head} {Tail}'", $"<{name}=\"{Head} {Tail}\">" })
                yield return JsonSerializer.Serialize(new { error = "a" + line });
        }
    }

    private static IEnumerable<string> InAddresses()
    {
        foreach (var name in WordsElsewhere.Concat(OnlySecrets))
        {
            foreach (var value in new[] { $"{Head}{Tail}", $"{Head}.a%2Bb,c;d:e(f)-_~/?={Tail}%3D" })
            {
                foreach (var start in new[] { "?", "?a=1&", "?a=1&amp;", "?a=1\\u0026" })
                    yield return $"https://x.test/f{start}{name}={value}";
                foreach (var start in new[] { "%3F", "%3Fa%3D1%26", "%3fa%3d1%26", "%23" })
                    yield return $"https://a.test/?next=https%3A%2F%2Fb.test%2F{start}{name}%3D{value}";
            }
        }
    }

    // "Bearer" counts where a value begins, and nowhere else.
    private static readonly string[] BeforeBearer =
    [
        "", " ", "\u00a0", "\t", "a\n", "a\r\n  ", "\"", "'", "\" ", "\\\"", "\\u0022", "\\u0027", "[", "[ ", "(", "[Authorization, ", "Authorization,", "value: ", "value:", "value:\u00a0", "value:\\t", "value:\\u00a0", "value=", "value = ",
        "{\"error\":\"first line\\n", "{\"error\":\"first line\\r\\n ", "'Accept': 'x', '"
    ];

    private static IEnumerable<string> Bearers() => ByThemselves().Where(t => t.StartsWith("bearer", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> ByThemselves()
    {
        foreach (var scheme in new[] { "Bearer", "bearer", "BEARER" })
        {
            foreach (var blank in new[] { " ", "  ", "\t", "\u00a0" })
            {
                yield return $"{scheme}{blank}{Head}.a/b+c-d_e~{Tail}==";
                yield return $"{scheme}{blank}{Head}12345{Tail}";
                yield return JsonSerializer.Serialize(new { a = $"{scheme}{blank}{Head}.a/b+c-d_e~{Tail}==" });
            }
        }

        yield return $"hf_{Head}abcdefghijk{Tail}";
        yield return $"hf_{Head}abcdefghijklmnopqrstuvwxyz{Tail}";
        yield return $"eyJ{Head}hbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0-_x.dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk{Tail}";
        yield return $"eyJ{Head}.e30.{Tail}";
    }

    public static TheoryData<string> Forms => ["assignments", "json", "addresses", "by themselves", "bearer"];

    // The proof in place of examples: every form with every surrounding.
    [Theory]
    [MemberData(nameof(Forms))]
    public void WhatCanOnlyBeAKey_NeverSurvives(string form)
    {
        var forms = form switch { "assignments" => Assignments(), "json" => InJson(), "addresses" => InAddresses(), "bearer" => Bearers(), _ => ByThemselves().Except(Bearers()) };
        var beginnings = form == "bearer" ? BeforeBearer : Before;
        var built = 0;
        var isAll = Environment.GetEnvironmentVariable("STUDIO_TESTS_ALL_SECRETS") == "1";
        var left = new System.Collections.Concurrent.ConcurrentQueue<string>();

        // Not every core: other tests of this run save files at the same time, and give up after a few tries.
        // A run takes two of the endings for each core and beginning, other ones each time; with the variable all of them (30 million texts).
        Parallel.ForEach(forms, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) }, (core, _, number) =>
        {
            for (var b = 0; b < beginnings.Length; b++)
            {
                for (var a = 0; a < (isAll ? After.Length : 2); a++)
                {
                    var (before, after) = (beginnings[b], After[(int)((number + b + a) % After.Length)]);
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

    // And how much goes: the rest of the line, or in a text with a structure the value alone.
    [Theory]
    [InlineData("Authorization: Bearer S3CR3T and more\nHost: x", "Authorization: ***\nHost: x")]
    [InlineData("Invalid key: api_key=\"S3CR3T\" given, try again\r\nnext", "Invalid key: api_key=***\r\nnext")]
    [InlineData("headers[\"X-Api-Key\"] = S3CR3T", "headers[\"X-Api-Key\"] = ***")]
    [InlineData("headers[\"X-Api-Key\"] = \"S3CR3T\", \"and more\"", "headers[\"X-Api-Key\"] = ***")]
    [InlineData("{ accessToken => S3CR3T }", "{ accessToken => ***")]
    [InlineData("Studio.exe /electronPort=8000 /electronAuthToken=S3CR3T /x", "Studio.exe /electronPort=8000 /electronAuthToken=***")]
    [InlineData("{\"error\":\"first line\\napi_key=S3CR3T\"}", "{\"error\":\"first line\\napi_key=***")]
    [InlineData("{\"accessToken\":\"S3CR3T\",\"a\":1}", "{\"accessToken\":\"***\",\"a\":1}")]
    [InlineData("{\"api_key\": \"S3CR3T \\\" and more\", \"a\": 1}", "{\"api_key\": \"***\", \"a\": 1}")]
    [InlineData("{\"text\":\"{\\u0022apiKey\\u0022:\\u0022S3CR3T\\u0022,\\u0022a\\u0022:1}\"}", "{\"text\":\"{\\u0022apiKey\\u0022:\\u0022***\\u0022,\\u0022a\\u0022:1}\"}")]
    [InlineData("{\"Authorization\":[\"Digest S3CR3T\", \"]\"],\"a\":1}", "{\"Authorization\":***,\"a\":1}")]
    [InlineData("{\"client_secret\":{\"v\":\"S3CR3T}\"},\"a\":1}", "{\"client_secret\":***,\"a\":1}")]
    [InlineData("{\"apiKey\":null,\"api_key\":true,\"idToken\":-1.5e3,\"id_token\":\"\"}", "{\"apiKey\":null,\"api_key\":true,\"idToken\":-1.5e3,\"id_token\":\"\"}")]
    [InlineData("https://civitai.com/api/download/1?type=Model&token=S3CR3T&format=x", "https://civitai.com/api/download/1?type=Model&token=***&format=x")]
    [InlineData("https://x.test/f?key=S3CR3T#part and", "https://x.test/f?key=***#part and")]
    [InlineData("see \"https://x.test/f?sig=S3CR3T%3D\" there", "see \"https://x.test/f?sig=***\" there")]
    [InlineData("{\"next\":\"https://x.test/?a=1\\u0026token=S3CR3T\\u0026b=2\",\"c\":1}", "{\"next\":\"https://x.test/?a=1\\u0026token=***\\u0026b=2\",\"c\":1}")]
    [InlineData("https://a.test/?next=https%3A%2F%2Fb.test%3Ftoken%3DS3CR3T%26a%3D1&b=2", "https://a.test/?next=https%3A%2F%2Fb.test%3Ftoken%3D***%26a%3D1&b=2")]
    [InlineData("https://x.test/f?X-Amz-Date=1&X-Amz-Credential=S3CR3T%2F2026&X-Amz-Signature=S3CR3T", "https://x.test/f?X-Amz-Date=1&X-Amz-Credential=***&X-Amz-Signature=***")]
    [InlineData("sent with: Bearer 0123456789abcdef yesterday", "sent with: Bearer *** yesterday")]
    [InlineData("[Authorization, Bearer 0123456789abcdef]", "[Authorization, Bearer ***]")]
    [InlineData("\"Bearer abcdefghijklmnoP\"", "\"Bearer ***\"")]
    [InlineData("{\"api_key\": *** S3CR3T, \"a\": 1}\nnext", "{\"api_key\": ***\nnext")]
    [InlineData("{\"api_key\": ***S3CR3T}", "{\"api_key\": ***")]
    [InlineData("{\"api_key\": ***, \"a\": 1}", "{\"api_key\": ***, \"a\": 1}")]
    [InlineData("hf_abcdefghijklmnopqrst was refused", "*** was refused")]
    [InlineData("(eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.abc-_9)", "(***)")]
    public void HowMuchGoes(string text, string expected) => LogSecretPatterns.Redact(text).Should().Be(expected);

    // What a fault is found by, and what a prompt, a path or a server's sentence looks like. Nearly all are the reviewers'.
    [Theory]
    [InlineData(@"The picture E:\Datasets\token = sig\Bearer of light\V1\key=value (3).png could not be read.")]
    [InlineData(@"E:\Loras\Basic Instinct style\Basic training v2.safetensors")]
    [InlineData("Prompt: masterpiece, a bearer of the ring, token=sks woman, signature, Bearer flag, <lora:Basic Anime:0.8>")]
    [InlineData("Negative prompt: signature, watermark, sig, text. Trigger token: sks")]
    [InlineData("Tokenizer error: expected token = ')' but got token ';' at line 3")]
    [InlineData("SqliteException (0x80004005): SQLite Error 19: 'UNIQUE constraint failed: Files.Key'.")]
    [InlineData("Failed executing DbCommand (3ms) [Parameters=[@p0='5' (DbType = Int64), @signature='abc' (Size = 3)], CommandType='Text', CommandTimeout='30']\nSELECT \"m\".\"Id\", \"m\".\"Token\" FROM \"Models\" AS \"m\" WHERE \"m\".\"Token\" = @token AND \"m\".\"Signature\" = 'x' LIMIT 1")]
    [InlineData("{\"id\":5,\"name\":\"Basic Pony\",\"trainedWords\":[\"token\",\"sks\"],\"token\":[\"sks\",\"woman\"],\"baseModel\":\"SDXL\",\"error\":\"Unauthorized\"}")]
    [InlineData("python main.py --token-limit=75 --class_token=person --token woman --instance_prompt=\"photo of sks\" --max_token_length=225 --sig 1")]
    [InlineData("System.Text.Json.JsonException: 'S' is an invalid start of a value. Path: $.token | LineNumber: 0 | BytePositionInLine: 1.")]
    [InlineData("401 (Unauthorized). WWW-Authenticate: Bearer realm=\"civitai\", error=\"invalid_token\"")]
    [InlineData("{\"error\":\"invalid_token\",\"error_description\":\"Bearer token is missing or expired\"}")]
    [InlineData("A Basic scheme was expected. Basic authentication is not supported. Bearer authentication failed for host civitai.com")]
    [InlineData(@"E:\Loras\Shield Bearer Pony.safetensors")]
    [InlineData(@"E:\Loras\Bearer Illustrious_v2_final.safetensors, Standard Bearer Illustrious_v2_final.safetensors")]
    [InlineData("a torch bearer photorealistic_lighting, 8k, Torch Bearer Photorealistic_Lighting_V2")]
    [InlineData("Bearer authentication/authorization is not supported by huggingface.co")]
    [InlineData("{\"error\":\"Bearer authentication/authorization is not supported\"}")]
    [InlineData("value: Bearer 0123456789abcde")]
    [InlineData("hf_abcdefghijklmnopqrs is one too short")]
    [InlineData("The JSON value could not be converted. Unexpected character after token = 5, path 'a'")]
    [InlineData("Model signature = v_prediction, sig = 0.03, 20 steps, sampler = euler")]
    [InlineData("Method GetTokens(token = null) failed, cancellationToken=System.Threading.CancellationToken, token=System.Threading.CancellationToken")]
    [InlineData(@"Could not find E:\Models\signature=artist\style.safetensors in E:\Models")]
    [InlineData(@"Could not find 'E:\My Models\sig=5 of 8\style.safetensors' (code 2), tried 3 times")]
    [InlineData("File \"train.py\", line 5, in <module>: tokenizer.token = tokens[0]  # Basic check")]
    [InlineData(@"An item with the same key has already been added. Key: E:\Loras\style.safetensors")]
    [InlineData("Could not load file or assembly 'SkiaSharp, Version=4.159.0.0, Culture=neutral, PublicKeyToken=0738eb9f132ed756'.")]
    [InlineData("{\"key\":\"Textures\",\"id\":5}")]
    [InlineData("monkey: a small one, design: flat, config: none, trigger token: sks woman, sig: x")]
    [InlineData(@"The file E:\Loras\key: old\token\sig.png could not be read")]
    [InlineData("https://x.test/f?keyword=cat&monkey=1&design=flat&page_token_count=2&tokens=75&mytoken=1")]
    [InlineData("design=flat; assign = 3; max_tokens=75; csrf-token-name=a; key=value; Key = 5, password: none")]
    [InlineData("valid_token=sks woman, android-token: none, paidToken = 3, reauthorization: soon")]
    [InlineData("The significant signatures of the tokens. An API key is needed; api_key and accessToken are its names.")]
    [InlineData("0123456789abcdef0123456789abcdef is a hash, hf_short is none, eyJust.a is none")]
    [InlineData("""
        System.IO.IOException: The process cannot access the file 'E:\Datasets\sig\V1\key.png' because it is being used by another process.
           at DiffusionNexus.Studio.Core.Settings.ApiKeys.GetAsync(ApiKeyKind kind, CancellationToken ct) in E:\Repos\Studio\ApiKeys.cs:line 92
           at System.Collections.Generic.Dictionary`2.TryInsert(TKey key, TValue value, InsertionBehavior behavior)
           at Microsoft.AspNetCore.Antiforgery.DefaultAntiforgeryTokenStore.GetRequestTokensAsync(HttpContext httpContext)
        """)]
    public void OrdinaryText_StaysAsItIs(string text) => LogSecretPatterns.Redact(text).Should().Be(text);

    [Fact]
    public void AnAnswerOfCivitai_LosesTheKeyInItsNextPageAlone() =>
        LogSecretPatterns.Redact("{\"name\":\"Basic Pony\",\"token\":[\"sks\",\"woman\"],\"nextPage\":\"https://civitai.com/api/v1/models?cursor=1&token=S3CR3T&limit=5\"}")
            .Should().Be("{\"name\":\"Basic Pony\",\"token\":[\"sks\",\"woman\"],\"nextPage\":\"https://civitai.com/api/v1/models?cursor=1&token=***&limit=5\"}");

    [Fact]
    public void Json_StaysJson_WhenAStringIsHiddenInIt()
    {
        var parsed = 0;
        foreach (var text in InJson().Where(t => t.StartsWith('{') && t.EndsWith('}') && !t.StartsWith("{\"error\"")))
        {
            // A list or an object goes as a whole: that may break the shape.
            JsonNode Innermost(string json)
            {
                var node = JsonNode.Parse(json)!.AsObject();
                return node.First() is { Key: "inner" or "outer" } nested ? Innermost(nested.Value!.GetValue<string>()) : node.First().Value!;
            }

            if (Innermost(text) is not JsonValue) continue;
            Innermost(LogSecretPatterns.Redact(text)).GetValue<string>().Should().Be("***", text);
            parsed++;
        }

        parsed.Should().BeGreaterThan(1000);
    }

    [Fact]
    public void WhatWasHidden_IsLeftAloneTheSecondTime()
    {
        foreach (var text in Assignments().Concat(InAddresses()).Concat(InJson()).Concat(ByThemselves()))
        {
            var once = LogSecretPatterns.Redact(text);
            LogSecretPatterns.Redact(once).Should().Be(once);
        }
    }

    public static TheoryData<string, string> Hostile => new()
    {
        { "", "a" }, { "", "token" }, { "", "api_key" }, { "", "api_key " }, { "", "api_key=" }, { "", "api_key\"" }, { "", "\"api_key\"" }, { "", "\"api_key\":" }, { "", "\"api_key\":5" }, { "", "\"api_key\":[" },
        { "\"api_key\":[", "\\" }, { "\"api_key\":[", "\"" }, { "\"api_key\":\"", "\\\"" }, { "", "\"api_key\":\"\"" }, { "api_key", " " }, { "api_key", "\\" }, { "", "authorization" }, { "", "Authorization\n" }, { "", "Bearer " },
        { "Bearer", " " }, { "", "Bearer abc\\u002b" }, { "", ":Bearer " }, { ":", " \\t" }, { "", ":Bearer aaaaaaaaaaaaaaaa " }, { "", "Bearer aaaaaaaaaaaaaaa " }, { "", "?key=" }, { "?key=", "\\" }, { "?key=", "%2b" }, { "", "%3Fkey%3D" }, { "", "hf_" }, { "hf_", "a" }, { "", "eyJ" }, { "", "eyJ." }, { "", "eyJa.b" },
        { "eyJa.", "eyJ" }, { "", "\\neyJ" }, { "", "\\u0022" }, { "", "\\" }, { "", "x-amz-" }, { "", "sig" }
    };

    // Texts a pattern that goes back and forth takes minutes for, up to the million characters LogSecrets lets through. What is compared is the
    // work for a text and for one 16 times as long: 16 times the work is right, and a pattern that looks at everything again and again takes 256
    // times. The limit is in the middle, 64, because other programs share the caches and .NET collects its garbage in between. A time in seconds
    // would only say how busy the PC is.
    [Theory]
    [MemberData(nameof(Hostile))]
    public void ALongText_TakesNoMoreWorkThanItsLength(string first, string again)
    {
        string Text(int length) => new StringBuilder(first).Insert(first.Length, again, length / again.Length).Append(" Bearer a\n ?token=s3cr3t").ToString();
        static long Work(string text) => ThreadWork.Of(() => LogSecretPatterns.Redact(text));

        foreach (var length in new[] { 4_000, 62_500 })
        {
            var (text, longer) = (Text(length), Text(16 * length));
            var (work, more) = (Enumerable.Range(0, 3).Min(_ => Work(text)), long.MaxValue);

            for (var tries = 0; tries < 3 && more > Most(work); tries++)
                more = Math.Min(more, Work(longer));

            output.WriteLine($"{length:N0} characters: {work:N0} cycles, 16 times as many: {more:N0}, x{(double)more / work:F1}");
            more.Should().BeLessThanOrEqualTo(Most(work), $"{16 * length:N0} characters are 16 times {length:N0}");
        }

        // So little (some 10 ms) is fast enough, however it grew.
        static long Most(long work) => Math.Max(64 * work, 50_000_000);
    }
}
