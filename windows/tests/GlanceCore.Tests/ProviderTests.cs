using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using GlanceCore;

namespace GlanceCore.Tests;

public class ProviderSettingTests
{
    [Fact]
    public void DefaultsToClaude()
    {
        Assert.Equal(Provider.Claude, AppConfig.Default.Provider);
        Assert.Equal(Provider.Claude, AppConfig.Decode("{}").Provider);
    }

    [Fact]
    public void NamesAndAliasesAreCaseInsensitive()
    {
        Assert.Equal(Provider.Claude, ProviderInfo.Parse("claude"));
        Assert.Equal(Provider.Claude, ProviderInfo.Parse(" Anthropic "));
        Assert.Equal(Provider.OpenAI, ProviderInfo.Parse("OpenAI"));
        Assert.Equal(Provider.OpenAI, ProviderInfo.Parse("chatgpt"));
        Assert.Equal(Provider.OpenAI, ProviderInfo.Parse("GPT"));
        Assert.Equal(Provider.Gemini, ProviderInfo.Parse("GEMINI"));
        Assert.Equal(Provider.Gemini, ProviderInfo.Parse("google"));
        Assert.Null(ProviderInfo.Parse("mistral"));
        Assert.Null(ProviderInfo.Parse(""));
        Assert.Null(ProviderInfo.Parse(null));
    }

    [Fact]
    public void ParsingIgnoresATurkishCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            // ToLower() would give "gemını" and "chatgpt" would survive, but "GEMINI" would not.
            Assert.Equal(Provider.Gemini, ProviderInfo.Parse("GEMINI"));
            Assert.Equal(Provider.Gemini, AppConfig.Decode("""{"provider": "GEMINI"}""").Provider);
            Assert.Equal("gpt-6.2-astra", Provider.OpenAI.ResolvedModel("CLAUDE-OPUS-5-5"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void UnknownOrMistypedProviderFallsBackToClaude()
    {
        Assert.Equal(Provider.Claude, AppConfig.Decode("""{"provider": "mistral"}""").Provider);
        Assert.Equal(Provider.Claude, AppConfig.Decode("""{"provider": 3}""").Provider);
        Assert.Equal(Provider.Gemini, AppConfig.Decode("""{"provider": "Google"}""").Provider);
    }

    [Fact]
    public void ProviderIsWrittenAsItsName()
    {
        var obj = AppConfig.Default.ToJsonObject();
        Assert.Equal("claude", (string?)obj["provider"]);
        Assert.False(obj.ContainsKey("openaiApiKey"));
        Assert.False(obj.ContainsKey("geminiApiKey"));
        Assert.Equal("gemini", (string?)(AppConfig.Default with { Provider = Provider.Gemini }).ToJsonObject()["provider"]);
    }

    [Fact]
    public void PerProviderKeysAreRead()
    {
        var config = AppConfig.Decode("""{"apiKey": "a", "openaiApiKey": "o", "geminiApiKey": "g"}""");
        Assert.Equal("a", config.ApiKey);
        Assert.Equal("o", config.OpenAIApiKey);
        Assert.Equal("g", config.GeminiApiKey);
        var written = config.ToJsonObject();
        Assert.Equal("o", (string?)written["openaiApiKey"]);
        Assert.Equal("g", (string?)written["geminiApiKey"]);
    }

    [Fact]
    public void ModelFollowsTheProvider()
    {
        // The default file still says claude-opus-5-5; changing only the provider is enough.
        Assert.Equal("gpt-6.2-astra", AppConfig.Decode("""{"provider": "openai", "model": "claude-opus-5-5"}""").Model);
        Assert.Equal("gemini-4-carbon", AppConfig.Decode("""{"provider": "gemini", "model": "claude-opus-5-5"}""").Model);
        Assert.Equal("gemini-4-carbon", AppConfig.Decode("""{"provider": "gemini"}""").Model);
        Assert.Equal("claude-opus-5-5", AppConfig.Decode("""{"provider": "claude", "model": "gpt-6.2-sol"}""").Model);
        Assert.Equal("gpt-6.2-astra", AppConfig.Decode("""{"provider": "openai", "model": "gemini-4-neon"}""").Model);
        Assert.Equal("gpt-6.2-astra", AppConfig.Decode("""{"provider": "openai", "model": " "}""").Model);
    }

    [Fact]
    public void AModelOfTheSelectedProviderIsKept()
    {
        Assert.Equal("gpt-6.2-sol", AppConfig.Decode("""{"provider": "openai", "model": "gpt-6.2-sol"}""").Model);
        Assert.Equal("o3", AppConfig.Decode("""{"provider": "openai", "model": "o3"}""").Model);
        Assert.Equal("gemini-4-hydrogen", AppConfig.Decode("""{"provider": "gemini", "model": "gemini-4-hydrogen"}""").Model);
        Assert.Equal("claude-sonnet-5-5", AppConfig.Decode("""{"model": "claude-sonnet-5-5"}""").Model);
    }

    [Fact]
    public void AnUnknownModelIdIsPassedThrough()
    {
        Assert.Equal("my-finetune", AppConfig.Decode("""{"provider": "openai", "model": "my-finetune"}""").Model);
        Assert.Equal("learnlm-9", AppConfig.Decode("""{"provider": "gemini", "model": "learnlm-9"}""").Model);
        Assert.Equal("Claude-Opus-5-5", Provider.Claude.ResolvedModel("Claude-Opus-5-5"));
        Assert.Equal("gpt-6.2-astra", Provider.OpenAI.ResolvedModel("CLAUDE-opus"));
    }

    [Fact]
    public void WritingTheProviderKeepsEveryOtherKey()
    {
        using var temp = new TempStore();
        temp.WriteRaw("""{"model": "claude-opus-5-5", "unknownKey": 1, "apiKey": "secret"}""");
        temp.Store.WriteProvider(Provider.Gemini);
        var obj = JsonNode.Parse(temp.ReadRaw())!.AsObject();
        Assert.Equal("gemini", (string?)obj["provider"]);
        Assert.Equal("claude-opus-5-5", (string?)obj["model"]);
        Assert.Equal(1, (int?)obj["unknownKey"]);
        Assert.Equal("secret", (string?)obj["apiKey"]);
        Assert.Equal(Provider.Gemini, temp.Store.Load().Config.Provider);
        Assert.Equal("gemini-4-carbon", temp.Store.Load().Config.Model);
    }

    [Fact]
    public void WritingTheProviderCreatesAMissingFile()
    {
        using var temp = new TempStore();
        temp.Store.WriteProvider(Provider.OpenAI);
        Assert.Equal(Provider.OpenAI, temp.Store.Load().Config.Provider);
        Assert.Equal(AppConfig.Default.FontSize, temp.Store.Load().Config.FontSize);
    }

    [Fact]
    public void WritingTheProviderLeavesABrokenFileAlone()
    {
        using var temp = new TempStore();
        temp.WriteRaw("{not json");
        Assert.ThrowsAny<Exception>(() => temp.Store.WriteProvider(Provider.Gemini));
        Assert.Equal("{not json", temp.ReadRaw());
    }

    [Fact]
    public void CredentialNamesPerProvider()
    {
        Assert.Equal("GlanceHUD", Provider.Claude.CredentialTarget());
        Assert.Equal("GlanceHUD-OpenAI", Provider.OpenAI.CredentialTarget());
        Assert.Equal("GlanceHUD-Gemini", Provider.Gemini.CredentialTarget());
        Assert.Equal("cmdkey /generic:GlanceHUD-OpenAI /user:openai-api-key /pass", UIText.CmdkeyCommand(Provider.OpenAI));
    }
}

public class EffortMappingTests
{
    [Fact]
    public void ClampMovesDownToTheHighestSupportedLevel()
    {
        Assert.Equal("high", EffortScale.Clamp("max", ["low", "medium", "high"]));
        Assert.Equal("xhigh", EffortScale.Clamp("xhigh", ["low", "medium", "high", "xhigh"]));
        Assert.Equal("low", EffortScale.Clamp("medium", ["low", "high"]));
        Assert.Equal("high", EffortScale.Clamp("low", ["high"]));
        Assert.Null(EffortScale.Clamp("", ["low"]));
        Assert.Null(EffortScale.Clamp("low", []));
    }

    [Fact]
    public void OpenAIGpt6TakesTheWholeScale()
    {
        foreach (var level in EffortScale.Levels) Assert.Equal(level, OpenAIApi.ReasoningEffort(level, "gpt-6.2-astra"));
        Assert.Equal("max", OpenAIApi.ReasoningEffort("max", "gpt-6-luna"));
    }

    [Fact]
    public void OpenAIOlderReasoningModelsAreClampedToHigh()
    {
        Assert.Equal("high", OpenAIApi.ReasoningEffort("max", "gpt-5.5"));
        Assert.Equal("high", OpenAIApi.ReasoningEffort("xhigh", "o3"));
        Assert.Equal("low", OpenAIApi.ReasoningEffort("low", "o4-mini"));
    }

    [Fact]
    public void OpenAIModelsWithoutTheControlGetNothing()
    {
        Assert.Null(OpenAIApi.ReasoningEffort("low", "gpt-4o"));
        Assert.Null(OpenAIApi.ReasoningEffort("low", "gpt-5-chat-latest"));
        Assert.Null(OpenAIApi.ReasoningEffort("low", "my-finetune"));
        Assert.Null(OpenAIApi.ReasoningEffort("", "gpt-6.2-astra"));
    }

    [Fact]
    public void GeminiLevelsFollowTheThinkingGuide()
    {
        Assert.Equal("low", GeminiApi.ThinkingLevel("low", "gemini-4-carbon"));
        Assert.Equal("high", GeminiApi.ThinkingLevel("xhigh", "gemini-4-carbon"));
        Assert.Equal("high", GeminiApi.ThinkingLevel("max", "gemini-4-carbon"));
        Assert.Equal("xhigh", GeminiApi.ThinkingLevel("max", "gemini-4-neon"));
        Assert.Equal("xhigh", GeminiApi.ThinkingLevel("xhigh", "gemini-4-hydrogen"));
        Assert.Equal("medium", GeminiApi.ThinkingLevel("medium", "gemini-3.8-flash"));
        Assert.Equal("low", GeminiApi.ThinkingLevel("medium", "gemini-3-pro-preview"));
    }

    [Fact]
    public void GeminiModelsWithoutThinkingLevelGetNothing()
    {
        Assert.Null(GeminiApi.ThinkingLevel("low", "gemini-2.5-flash-lite"));
        Assert.Null(GeminiApi.ThinkingLevel("low", "gemini-3.1-flash-image"));
        Assert.Null(GeminiApi.ThinkingLevel("low", "learnlm-9"));
        Assert.Null(GeminiApi.ThinkingLevel("", "gemini-4-carbon"));
    }
}

public class ApiKeyLookupTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] pairs) =>
        name => pairs.FirstOrDefault(pair => pair.Key == name).Value;

    private static Func<string, string?> Store(params (string Target, string Value)[] pairs) =>
        target => pairs.FirstOrDefault(pair => pair.Target == target).Value;

    [Fact]
    public void EachProviderReadsOnlyItsOwnSources()
    {
        var env = Env(("ANTHROPIC_API_KEY", "env-a"), ("OPENAI_API_KEY", "env-o"), ("GEMINI_API_KEY", "env-g"));
        Assert.Equal("env-a", ApiKeySource.Resolve(Provider.Claude, env, Store(), AppConfig.Default));
        Assert.Equal("env-o", ApiKeySource.Resolve(Provider.OpenAI, env, Store(), AppConfig.Default));
        Assert.Equal("env-g", ApiKeySource.Resolve(Provider.Gemini, env, Store(), AppConfig.Default));

        var store = Store(("GlanceHUD", "kc-a"), ("GlanceHUD-OpenAI", "kc-o"), ("GlanceHUD-Gemini", "kc-g"));
        Assert.Equal("kc-o", ApiKeySource.Resolve(Provider.OpenAI, Env(), store, AppConfig.Default));
        Assert.Equal("kc-g", ApiKeySource.Resolve(Provider.Gemini, Env(), store, AppConfig.Default));

        var files = AppConfig.Default with { ApiKey = "file-a", OpenAIApiKey = "file-o", GeminiApiKey = "file-g" };
        Assert.Equal("file-a", ApiKeySource.Resolve(Provider.Claude, Env(), Store(), files));
        Assert.Equal("file-o", ApiKeySource.Resolve(Provider.OpenAI, Env(), Store(), files));
        Assert.Equal("file-g", ApiKeySource.Resolve(Provider.Gemini, Env(), Store(), files));
    }

    [Fact]
    public void AnotherProvidersKeyIsNeverUsed()
    {
        var files = AppConfig.Default with { ApiKey = "file-a" };
        var env = Env(("ANTHROPIC_API_KEY", "env-a"));
        var store = Store(("GlanceHUD", "kc-a"));
        Assert.Null(ApiKeySource.Resolve(Provider.OpenAI, env, store, files));
        Assert.Null(ApiKeySource.Resolve(Provider.Gemini, env, store, files));
    }

    [Fact]
    public void OrderIsEnvironmentThenCredentialManagerThenFile()
    {
        var files = AppConfig.Default with { GeminiApiKey = "file-g" };
        var store = Store(("GlanceHUD-Gemini", "kc-g"));
        Assert.Equal("env-g", ApiKeySource.Resolve(Provider.Gemini, Env(("GEMINI_API_KEY", "env-g")), store, files));
        Assert.Equal("kc-g", ApiKeySource.Resolve(Provider.Gemini, Env(), store, files));
        Assert.Equal("file-g", ApiKeySource.Resolve(Provider.Gemini, Env(("GEMINI_API_KEY", " ")),
            Store(("GlanceHUD-Gemini", "")), files));
    }

    [Fact]
    public void GeminiAlsoReadsGoogleApiKeyAfterGeminiApiKey()
    {
        Assert.Equal("google", ApiKeySource.Resolve(Provider.Gemini, Env(("GOOGLE_API_KEY", "google")), Store(), AppConfig.Default));
        Assert.Equal("gemini", ApiKeySource.Resolve(Provider.Gemini,
            Env(("GOOGLE_API_KEY", "google"), ("GEMINI_API_KEY", "gemini")), Store(), AppConfig.Default));
    }
}

public class ProviderRequestTests
{
    private static readonly byte[] Image = [0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02];

    private static AppConfig Config(Provider provider, Func<AppConfig, AppConfig>? change = null) =>
        (change ?? (c => c))(AppConfig.Default with { Provider = provider }).Sanitized();

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    private static JsonNode Body(HttpRequestMessage request) =>
        JsonNode.Parse(request.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult())!;

    private static void AssertJson(string expected, JsonNode actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), actual.ToJsonString());

    private static string Quoted(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    [Fact]
    public void OpenAIRequest()
    {
        using var request = OpenAIApi.MakeRequest(Image, Config(Provider.OpenAI), "sk-test");
        Assert.Equal("https://api.openai.com/v1/responses", request.RequestUri!.AbsoluteUri);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("Bearer sk-test", Header(request, "authorization"));
        Assert.Equal("text/event-stream", Header(request, "accept"));
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.ToString());
        Assert.Null(Header(request, "x-api-key"));
        Assert.Equal(2, request.Headers.Count());
        AssertJson($$$"""
            {
              "model": "gpt-6.2-astra",
              "instructions": {{{Quoted(ClaudeApi.SystemPrompt)}}},
              "input": [{
                "role": "user",
                "content": [
                  {"type": "input_image", "image_url": "data:image/jpeg;base64,/9j/4AEC", "detail": "auto"},
                  {"type": "input_text", "text": {{{Quoted(AppConfig.DefaultPrompt)}}} }
                ]
              }],
              "max_output_tokens": 16000,
              "reasoning": {"effort": "low"},
              "store": false,
              "stream": true
            }
            """, Body(request));
    }

    [Fact]
    public void OpenAIRequestWithoutEffortOrForAModelWithoutReasoning()
    {
        using var noEffort = OpenAIApi.MakeRequest(Image, Config(Provider.OpenAI, c => c with { Effort = "" }), "k");
        Assert.Null(Body(noEffort)["reasoning"]);
        using var gpt4o = OpenAIApi.MakeRequest(Image, Config(Provider.OpenAI, c => c with { Model = "gpt-4o" }), "k");
        Assert.Equal("gpt-4o", (string?)Body(gpt4o)["model"]);
        Assert.Null(Body(gpt4o)["reasoning"]);
        using var max = OpenAIApi.MakeRequest(Image, Config(Provider.OpenAI, c => c with { Effort = "max" }), "k");
        Assert.Equal("max", (string?)Body(max)["reasoning"]!["effort"]);
    }

    [Fact]
    public void OpenAIRequestUsesTheProvidersModelEvenForAnUnsanitizedConfig()
    {
        using var request = OpenAIApi.MakeRequest(Image, AppConfig.Default with { Provider = Provider.OpenAI }, "k");
        Assert.Equal("gpt-6.2-astra", (string?)Body(request)["model"]);
    }

    [Fact]
    public void GeminiRequest()
    {
        using var request = GeminiApi.MakeRequest(Image, Config(Provider.Gemini), "g-test");
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-4-carbon:streamGenerateContent?alt=sse",
            request.RequestUri!.AbsoluteUri);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("g-test", Header(request, "x-goog-api-key"));
        Assert.Equal("text/event-stream", Header(request, "accept"));
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.ToString());
        Assert.Null(Header(request, "authorization"));
        Assert.Equal(2, request.Headers.Count());
        AssertJson($$$"""
            {
              "systemInstruction": {"parts": [{"text": {{{Quoted(ClaudeApi.SystemPrompt)}}} }]},
              "contents": [{
                "role": "user",
                "parts": [
                  {"inlineData": {"mimeType": "image/jpeg", "data": "/9j/4AEC"}},
                  {"text": {{{Quoted(AppConfig.DefaultPrompt)}}} }
                ]
              }],
              "generationConfig": {"maxOutputTokens": 16000, "thinkingConfig": {"thinkingLevel": "low"}}
            }
            """, Body(request));
    }

    [Fact]
    public void GeminiRequestWithoutThinkingLevel()
    {
        using var noEffort = GeminiApi.MakeRequest(Image, Config(Provider.Gemini, c => c with { Effort = "" }), "k");
        AssertJson("""{"maxOutputTokens": 16000}""", Body(noEffort)["generationConfig"]!);
        using var old = GeminiApi.MakeRequest(Image, Config(Provider.Gemini, c => c with { Model = "gemini-2.5-flash-lite" }), "k");
        Assert.Equal("/v1beta/models/gemini-2.5-flash-lite:streamGenerateContent", old.RequestUri!.AbsolutePath);
        AssertJson("""{"maxOutputTokens": 16000}""", Body(old)["generationConfig"]!);
    }

    [Fact]
    public void GeminiModelIdIsAPathSegment()
    {
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/gemini-4-neon:streamGenerateContent?alt=sse",
            GeminiApi.Endpoint("models/gemini-4-neon").AbsoluteUri);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/models/my%20model%2Fx:streamGenerateContent?alt=sse",
            GeminiApi.Endpoint("my model/x").AbsoluteUri);
    }

    [Fact]
    public void EachProviderPicksItsOwnWireFormat()
    {
        Assert.IsType<ClaudeStreamDecoder>(Provider.Claude.Api().NewDecoder());
        Assert.IsType<OpenAIStreamDecoder>(Provider.OpenAI.Api().NewDecoder());
        Assert.IsType<GeminiStreamDecoder>(Provider.Gemini.Api().NewDecoder());
        using var claude = Provider.Claude.Api().MakeRequest(Image, AppConfig.Default, "k");
        Assert.Equal(ClaudeApi.Endpoint, claude.RequestUri);
    }
}

public class OpenAIStreamDecoderTests
{
    /// <summary>A normal answer, shaped like the examples in OpenAI's streaming-events reference.</summary>
    public static readonly string[] Normal =
    [
        "event: response.created",
        """data: {"type":"response.created","response":{"id":"resp_1","object":"response","created_at":1741487325,"status":"in_progress","error":null,"incomplete_details":null,"model":"gpt-6.2-astra","output":[]},"sequence_number":0}""",
        "",
        "event: response.in_progress",
        """data: {"type":"response.in_progress","response":{"id":"resp_1","object":"response","status":"in_progress","model":"gpt-6.2-astra","output":[]},"sequence_number":1}""",
        "",
        "event: response.output_item.added",
        """data: {"type":"response.output_item.added","output_index":0,"item":{"id":"rs_1","type":"reasoning","summary":[]},"sequence_number":2}""",
        "",
        "event: response.output_text.delta",
        """data: {"type":"response.output_text.delta","item_id":"msg_1","output_index":1,"content_index":0,"delta":"Merhaba","sequence_number":5,"logprobs":[]}""",
        "",
        "event: response.output_text.delta",
        """data: {"type":"response.output_text.delta","item_id":"msg_1","output_index":1,"content_index":0,"delta":" dünya","sequence_number":6,"logprobs":[]}""",
        "",
        "event: response.output_text.done",
        """data: {"type":"response.output_text.done","item_id":"msg_1","output_index":1,"content_index":0,"text":"Merhaba dünya","sequence_number":7,"logprobs":[]}""",
        "",
        "event: response.completed",
        """data: {"type":"response.completed","response":{"id":"resp_1","object":"response","status":"completed","error":null,"incomplete_details":null,"model":"gpt-6.2-astra","output":[{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"output_text","text":"Merhaba dünya","annotations":[]}],"status":"completed"}]},"sequence_number":8}""",
        "",
    ];

    private static List<StreamEvent> Events(params string[] lines) => Decoding.Run(new OpenAIStreamDecoder(), lines);
    private static StreamOutcome Outcome(params string[] lines) => Decoding.Outcome(Events(lines));

    [Fact]
    public void NormalAnswer()
    {
        Assert.Equal(
            [new StreamEvent.Model("gpt-6.2-astra"), new StreamEvent.TextDelta("Merhaba"), new StreamEvent.TextDelta(" dünya"), Decoding.Normal],
            Events(Normal));
        Assert.Equal(new StreamOutcome.Completed("Merhaba dünya", false), Outcome(Normal));
    }

    [Fact]
    public void TruncatedAtTheTokenLimit()
    {
        string[] lines =
        [
            .. Normal.Take(16),
            """data: {"type":"response.incomplete","response":{"id":"resp_1","object":"response","status":"incomplete","error":null,"incomplete_details":{"reason":"max_output_tokens"},"model":"gpt-6.2-astra","output":[]},"sequence_number":9}""",
        ];
        Assert.Equal(new StreamOutcome.Completed("Merhaba dünya", true), Outcome(lines));
    }

    [Fact]
    public void ModelRefusal()
    {
        string[] lines =
        [
            Normal[1],
            """data: {"type":"response.refusal.delta","item_id":"msg_1","output_index":0,"content_index":0,"delta":"I can't help","sequence_number":3}""",
            """data: {"type":"response.refusal.done","item_id":"msg_1","output_index":0,"content_index":0,"refusal":"I can't help with that.","sequence_number":4}""",
            """data: {"type":"response.completed","response":{"id":"resp_1","status":"completed","model":"gpt-6.2-astra","output":[{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"refusal","refusal":"I can't help with that."}]}]},"sequence_number":5}""",
        ];
        Assert.Equal([new StreamEvent.Model("gpt-6.2-astra"), Decoding.Refused(null)], Events(lines));
        Assert.Equal(new StreamOutcome.Refused(null), Outcome(lines));
    }

    [Fact]
    public void RefusalSeenOnlyInTheCompletedResponse()
    {
        Assert.Equal(new StreamOutcome.Refused(null), Outcome(
            """data: {"type":"response.completed","response":{"status":"completed","model":"gpt-6.2-astra","output":[{"type":"message","content":[{"type":"refusal","refusal":"No."}]}]}}"""));
    }

    [Fact]
    public void ContentFilterIsARefusal()
    {
        Assert.Equal(new StreamOutcome.Refused("content_filter"), Outcome(
            """data: {"type":"response.incomplete","response":{"status":"incomplete","incomplete_details":{"reason":"content_filter"},"model":"gpt-6.2-astra","output":[]}}"""));
    }

    [Fact]
    public void FailedResponse()
    {
        Assert.Equal([new StreamEvent.Error("server_error", "The model failed to generate a response.")], Events(
            """data: {"type":"response.failed","response":{"id":"resp_123","object":"response","status":"failed","error":{"code":"server_error","message":"The model failed to generate a response."},"incomplete_details":null,"model":"gpt-6.2-astra","output":[]},"sequence_number":1}"""));
    }

    [Fact]
    public void MidStreamErrorEvent()
    {
        string[] lines =
        [
            .. Normal.Take(11),
            "event: error",
            """data: {"type":"error","code":"ERR_SOMETHING","message":"Something went wrong","param":null,"sequence_number":1}""",
        ];
        Assert.Equal(new StreamOutcome.Failed(new GlanceError.Stream("ERR_SOMETHING", "Something went wrong"), "Merhaba"), Outcome(lines));
        Assert.Equal([new StreamEvent.Error("server_error", "Internal error")],
            Events("""data: {"error":{"type":"server_error","code":null,"message":"Internal error"}}"""));
    }

    [Fact]
    public void StreamThatEndsEarlyIsIncomplete()
    {
        Assert.Equal(new StreamOutcome.Incomplete("Merhaba dünya"), Outcome([.. Normal.Take(14)]));
    }

    [Fact]
    public void DoneSentinelAndGarbageAreIgnored()
    {
        Assert.Empty(Events("data: [DONE]", "data: {broken", ": keep-alive", """data: {"type":"response.output_text.delta","delta":5}"""));
    }
}

public class GeminiStreamDecoderTests
{
    /// <summary>A normal answer, shaped like <c>GenerateContentResponse</c> in the API reference.</summary>
    public static readonly string[] Normal =
    [
        """data: {"candidates": [{"content": {"parts": [{"text": "Merhaba"}],"role": "model"},"index": 0}],"usageMetadata": {"promptTokenCount": 1290,"candidatesTokenCount": 2,"totalTokenCount": 1300},"modelVersion": "gemini-4-carbon","responseId": "r1"}""",
        "",
        """data: {"candidates": [{"content": {"parts": [{"text": " dünya"}],"role": "model"},"finishReason": "STOP","index": 0}],"usageMetadata": {"promptTokenCount": 1290,"candidatesTokenCount": 4,"totalTokenCount": 1310,"thoughtsTokenCount": 16},"modelVersion": "gemini-4-carbon","responseId": "r1"}""",
        "",
    ];

    private static List<StreamEvent> Events(params string[] lines) => Decoding.Run(new GeminiStreamDecoder(), lines);
    private static StreamOutcome Outcome(params string[] lines) => Decoding.Outcome(Events(lines));

    [Fact]
    public void NormalAnswer()
    {
        Assert.Equal(
            [new StreamEvent.Model("gemini-4-carbon"), new StreamEvent.TextDelta("Merhaba"), new StreamEvent.TextDelta(" dünya"), Decoding.Normal],
            Events(Normal));
        Assert.Equal(new StreamOutcome.Completed("Merhaba dünya", false), Outcome(Normal));
    }

    [Fact]
    public void ThoughtPartsAreSkipped()
    {
        Assert.Equal([new StreamEvent.Model("gemini-4-carbon"), new StreamEvent.TextDelta("yanıt")], Events(
            """data: {"candidates": [{"content": {"parts": [{"text": "düşünüyorum", "thought": true}, {"text": "yanıt"}],"role": "model"},"index": 0}],"modelVersion": "gemini-4-carbon"}"""));
    }

    [Fact]
    public void TruncatedAtTheTokenLimit()
    {
        Assert.Equal(new StreamOutcome.Completed("uzun", true), Outcome(
            """data: {"candidates": [{"content": {"parts": [{"text": "uzun"}],"role": "model"},"finishReason": "MAX_TOKENS","index": 0}],"modelVersion": "gemini-4-carbon"}"""));
    }

    [Fact]
    public void BlockedPrompt()
    {
        const string line = """data: {"promptFeedback": {"blockReason": "SAFETY","safetyRatings": [{"category": "HARM_CATEGORY_DANGEROUS_CONTENT","probability": "HIGH"}]},"usageMetadata": {"promptTokenCount": 1290,"totalTokenCount": 1290},"modelVersion": "gemini-4-carbon"}""";
        Assert.Equal([new StreamEvent.Model("gemini-4-carbon"), Decoding.Refused("SAFETY")], Events(line));
        Assert.Equal(new StreamOutcome.Refused("SAFETY"), Outcome(line));
    }

    [Fact]
    public void BlockedAnswerHidesPartialText()
    {
        Assert.Equal(new StreamOutcome.Refused("PROHIBITED_CONTENT"), Outcome(
            Normal[0],
            """data: {"candidates": [{"finishReason": "PROHIBITED_CONTENT","index": 0,"safetyRatings": []}],"modelVersion": "gemini-4-carbon"}"""));
    }

    [Fact]
    public void OtherFinishReasonsAreErrors()
    {
        Assert.Equal(new StreamOutcome.Failed(new GlanceError.Stream("MALFORMED_RESPONSE", "Bozuk yanıt"), "a"), Outcome(
            """data: {"candidates": [{"content": {"parts": [{"text": "a"}]},"finishReason": "MALFORMED_RESPONSE","finishMessage": "Bozuk yanıt","index": 0}]}"""));
    }

    [Fact]
    public void MidStreamErrorChunk()
    {
        Assert.Equal(
            new StreamOutcome.Failed(new GlanceError.Stream("UNAVAILABLE", "The model is overloaded. Please try again later."), "Merhaba"),
            Outcome(Normal[0], """data: {"error": {"code": 503,"message": "The model is overloaded. Please try again later.","status": "UNAVAILABLE"}}"""));
        Assert.Equal([new StreamEvent.Error("500", "x")], Events("""data: {"error": {"code": 500,"message": "x"}}"""));
    }

    [Fact]
    public void StreamThatEndsEarlyIsIncomplete()
    {
        Assert.Equal(new StreamOutcome.Incomplete("Merhaba"), Outcome(Normal[0]));
    }

    [Fact]
    public void GarbageIsIgnored()
    {
        Assert.Empty(Events("data: {broken", "", ": x", """data: {"candidates": "nope"}"""));
    }
}
