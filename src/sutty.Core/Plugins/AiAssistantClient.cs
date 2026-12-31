using System.Net.Http.Headers;
using System.Net;
using System.Text.Json;

namespace sutty.Core.Plugins;

// The caller supplies the user's message. No terminal, filesystem or command-runner access.
public enum AiProvider { Ollama, LmStudio, OpenAi, Claude, Gemini, Vllm }
public sealed record AiTurn(string Question, string Answer);
public enum AiReplyLimit { Length, ContentFilter }
public sealed record AiReply(string Text, int? InputTokens, int? OutputTokens)
{
    public AiReplyLimit? Limit { get; init; }
    public AiTurn? HistoryTurn(string question) => Limit is null ? new(question, Text) : null;
}

public enum AssistantFailure { InvalidInput, Consent, Unauthorized, ExpiredKey, ContextLimit, Quota, RateLimit, Server, Offline, Timeout, InvalidResponse, Size, IncompatibleModel, ContentFilter }
public sealed class AssistantException(AssistantFailure failure) : Exception(failure.ToString())
{
    public AssistantFailure Failure { get; } = failure;
}

public static partial class AiAssistantClient
{
    public const int MaxPromptChars = 16000;
    public const int MaxImageBytes = 3 * 1024 * 1024;
    public const int MaxTurns = 6;
    public const int MaxHistoryChars = 32000;
    public const int MaxResponseBytes = 262144;
    internal const int MaxRequest = 65536;
    private static readonly HttpClient Shared = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
        MaxResponseHeadersLength = 32, PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ActivityHeadersPropagator = null
    }) { Timeout = Timeout.InfiniteTimeSpan };
    public static bool LocalOnly => Environment.GetEnvironmentVariable("SUTTY_AI_LOCAL_ONLY") == "1";

    public static bool IsCloud(AiProvider provider) =>
        provider is AiProvider.OpenAi or AiProvider.Claude or AiProvider.Gemini;

    /// <summary>Where "vllm serve" listens by default.</summary>
    public const string DefaultVllmServer = "http://127.0.0.1:8000";

    // The user runs the vLLM server and may have started it with a key.
    private static bool UsesKey(AiProvider provider) => IsCloud(provider) || provider == AiProvider.Vllm;

    /// <summary>
    /// The address of a vLLM server without a trailing slash or /v1, or null when it is not an
    /// http(s) address. A key belongs in its own field, never in the address.
    /// </summary>
    public static string? NormalizeServer(string? address)
    {
        address = address?.Trim() ?? "";
        if (!address.Contains("://", StringComparison.Ordinal)) address = "http://" + address;
        if (address.Length > 2048 || !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Host.Length == 0 ||
            uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0) return null;
        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.EndsWith("/v1", StringComparison.Ordinal)) path = path[..^3].TrimEnd('/');
        return uri.GetLeftPart(UriPartial.Authority) + path;
    }

    // With SUTTY_AI_LOCAL_ONLY, the address cannot lead to another computer either.
    private static string VllmUrl(string? server, string path)
    {
        var address = NormalizeServer(server ?? DefaultVllmServer) ?? throw new ArgumentException("Invalid server address.");
        if (LocalOnly && !new Uri(address).IsLoopback) throw new AssistantException(AssistantFailure.Consent);
        return address + path;
    }

    // Apply the same check before persisting editable fields and before sending.
    public static bool ContainsApiKey(string key, string model, string prompt = "",
        IReadOnlyList<AiAttachment>? attachments = null, IReadOnlyList<AiTurn>? history = null) =>
        key.Length > 0 && (model.Contains(key, StringComparison.Ordinal) ||
            prompt.Contains(key, StringComparison.Ordinal) ||
            history?.Any(t => t.Question.Contains(key) || t.Answer.Contains(key)) == true ||
            attachments?.Any(f => f.Name.Contains(key) || f.Text?.Contains(key) == true) == true);

    public static HttpRequestMessage CreateRequest(AiProvider provider, string model, string prompt,
        string apiKey, bool cloudConfirmed, AiEffort effort = AiEffort.Default,
        IReadOnlyList<AiTurn>? history = null, IReadOnlyList<AiAttachment>? attachments = null, string? server = null)
    {
        if (!Enum.IsDefined(provider)) throw new ArgumentException("Unknown provider.");
        if (IsCloud(provider) && (!cloudConfirmed || LocalOnly)) throw new InvalidOperationException("Cloud confirmation required.");
        if (!ValidModel(provider, model)) throw new ArgumentException("Invalid model ID.");
        if (provider == AiProvider.OpenAi && IncompatibleOpenAiModel(model))
            throw new AssistantException(AssistantFailure.IncompatibleModel);
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > MaxPromptChars)
            throw new ArgumentException("Invalid prompt length.");
        if (!UsesKey(provider)) apiKey = "";
        if (apiKey.Length > 4096 || apiKey.Any(c => c <= 32 || c >= 127) || (IsCloud(provider) && apiKey.Length == 0) ||
            ContainsApiKey(apiKey, model, prompt))
            throw new ArgumentException("Invalid API key.");

        if (!Enum.IsDefined(effort)) throw new ArgumentException("Invalid reasoning effort.");
        history ??= [];
        if (history.Count > MaxTurns || history.Sum(t => (long)t.Question.Length + t.Answer.Length) > MaxHistoryChars)
            throw new InvalidDataException("Context too large.");
        attachments ??= [];
        AiAttachment.Validate(attachments, provider);
        if (ContainsApiKey(apiKey, "", "", attachments, history))
            throw new ArgumentException("Invalid API key.");
        foreach (var file in attachments.Where(f => f.Text != null))
            prompt += $"\n\n--- {file.Name} ---\n{file.Text}";
        bool nativeStudio = provider == AiProvider.LmStudio && effort != AiEffort.Default;
        var url = provider switch
        {
            AiProvider.Ollama => "http://127.0.0.1:11434/v1/chat/completions",
            AiProvider.LmStudio when nativeStudio => "http://127.0.0.1:1234/api/v1/chat",
            AiProvider.LmStudio => "http://127.0.0.1:1234/v1/chat/completions",
            AiProvider.Vllm => VllmUrl(server, "/v1/chat/completions"),
            AiProvider.OpenAi => "https://api.openai.com/v1/chat/completions",
            AiProvider.Claude => "https://api.anthropic.com/v1/messages",
            AiProvider.Gemini => "https://generativelanguage.googleapis.com/v1beta/models/" +
                Uri.EscapeDataString(model) + ":generateContent",
            _ => throw new ArgumentException("Unknown provider.")
        };
        bool gemini = provider == AiProvider.Gemini;
        var messages = new List<object>();
        foreach (var turn in history)
        {
            messages.Add(gemini ? new { role = "user", parts = new[] { new { text = turn.Question } } }
                                : new { role = "user", content = turn.Question });
            messages.Add(gemini ? new { role = "model", parts = new[] { new { text = turn.Answer } } }
                                : new { role = "assistant", content = turn.Answer });
        }
        var parts = new List<object>();
        if (nativeStudio)
        {
            // The stateless native API accepts one input, without per-message role fields.
            if (history.Count != 0)
                parts.Add(new { type = "text", content = "Prior conversation (JSON):\n" + JsonSerializer.Serialize(history) });
            parts.Add(new { type = "text", content = prompt });
        }
        else parts.Add(gemini ? new { text = prompt } : new { type = "text", text = prompt });
        foreach (var file in attachments.Where(f => f.Text == null))
            parts.Add(file.AsPart(provider, nativeStudio));
        object content = parts.Count == 1 ? prompt : parts;
        messages.Add(gemini ? new { role = "user", parts } : new { role = "user", content });

        var level = effort.ToString().ToLowerInvariant();
        if (effort == AiEffort.On) level = provider == AiProvider.Ollama ? "medium" : "on";
        if (effort == AiEffort.None && provider == AiProvider.LmStudio) level = "off";
        int limit = effort switch
        {
            AiEffort.XHigh or AiEffort.Max => 32768,
            AiEffort.Default when !IsCloud(provider) => 2048,
            _ => 8192
        };
        var body = new Dictionary<string, object>();
        if (nativeStudio)
        {
            body["model"] = model;
            body["input"] = parts;
            body["reasoning"] = level;
            body["max_output_tokens"] = limit;
            body["store"] = false;
            body["stream"] = false;
        }
        else if (gemini)
        {
            var config = new Dictionary<string, object> { ["maxOutputTokens"] = limit };
            if (effort != AiEffort.Default)
                config["thinkingConfig"] = new { thinkingLevel = level.ToUpperInvariant() };
            body["contents"] = messages;
            body["generationConfig"] = config;
        }
        else
        {
            body["model"] = model;
            body["messages"] = messages;
            body[provider == AiProvider.OpenAi ? "max_completion_tokens" : "max_tokens"] = limit;
            if (provider == AiProvider.OpenAi) body["store"] = false;
            if (provider != AiProvider.Claude) body["stream"] = false;
            if (effort != AiEffort.Default)
            {
                if (provider == AiProvider.Claude) body["output_config"] = new { effort = level };
                else body["reasoning_effort"] = level;
            }
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body);
        if (bytes.Length > MaxRequest + (history.Count > 0 ? 196608 : 0) + (attachments.Count > 0 ? 9 * 1024 * 1024 : 0))
            throw new InvalidDataException("Request too large.");
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        Authenticate(request, provider, apiKey);
        return request;
    }

    private static bool ValidModel(AiProvider provider, string model) =>
        !string.IsNullOrWhiteSpace(model) && model.Length <= 128 &&
        model.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':' or '/') &&
        (provider != AiProvider.Gemini || !model.Contains('/'));

    private static void Authenticate(HttpRequestMessage request, AiProvider provider, string apiKey)
    {
        if (!UsesKey(provider) || (!IsCloud(provider) && apiKey.Length == 0)) return;
        if (apiKey.Length is 0 or > 4096 || apiKey.Any(c => c <= 32 || c >= 127))
            throw new ArgumentException("Invalid API key.");
        if (provider == AiProvider.Claude)
        {
            request.Headers.Add("x-api-key", apiKey);
            request.Headers.Add("anthropic-version", "2026-10-21");
        }
        else if (provider == AiProvider.Gemini)
            request.Headers.Add("x-goog-api-key", apiKey);
        else if (apiKey.Length > 0)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
    }

    public static Task<AiReply> AskAsync(AiProvider provider, string model, string prompt,
        string apiKey, bool cloudConfirmed, CancellationToken cancellationToken,
        AiEffort effort, IReadOnlyList<AiTurn> history, IReadOnlyList<AiAttachment>? attachments, string? server = null) =>
        SendAsync(Shared, TimeSpan.FromSeconds(90), provider, model, prompt, apiKey, cloudConfirmed,
            cancellationToken, effort, history, attachments, server);

    internal static async Task<AiReply> SendAsync(HttpClient client, TimeSpan timeout, AiProvider provider,
        string model, string question, string key, bool cloudConfirmed, CancellationToken token,
        AiEffort effort = AiEffort.Default, IReadOnlyList<AiTurn>? history = null, IReadOnlyList<AiAttachment>? attachments = null,
        string? server = null)
    {
        token.ThrowIfCancellationRequested();
        if (IsCloud(provider) && (!cloudConfirmed || LocalOnly)) throw new AssistantException(AssistantFailure.Consent);
        HttpRequestMessage message;
        try { message = CreateRequest(provider, model, question, key, cloudConfirmed, effort, history, attachments, server); }
        catch (InvalidDataException) { throw new AssistantException(AssistantFailure.Size); }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        { throw new AssistantException(AssistantFailure.InvalidInput); }
        using var request = message;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new AssistantException(await ClassifyFailureAsync(response, deadline.Token).ConfigureAwait(false));
            if (response.Content.Headers.ContentLength > MaxResponseBytes)
                throw new AssistantException(AssistantFailure.Size);
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var buffer = new byte[MaxResponseBytes + 1];
            int count = 0;
            while (count <= MaxResponseBytes)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(count), deadline.Token).ConfigureAwait(false);
                if (read == 0) break;
                count += read;
            }
            if (count > MaxResponseBytes) throw new AssistantException(AssistantFailure.Size);
            var answer = ParseReply(provider, buffer.AsMemory(0, count));
            deadline.Token.ThrowIfCancellationRequested();
            return UsesKey(provider) && key.Length > 0 ? answer with { Text = answer.Text.Replace(key, "[redacted]", StringComparison.Ordinal) } : answer;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (OperationCanceledException) { throw new AssistantException(AssistantFailure.Timeout); }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        { throw new AssistantException(AssistantFailure.Offline); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        { throw new AssistantException(AssistantFailure.InvalidResponse); }
    }

    public static string ParseResponse(AiProvider provider, byte[] utf8) => ParseReply(provider, utf8).Text;

    private static AiReply ParseReply(AiProvider provider, ReadOnlyMemory<byte> utf8)
    {
        if (!Enum.IsDefined(provider) || utf8.Length > MaxResponseBytes)
            throw new InvalidDataException("Invalid response.");
        using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions { MaxDepth = 32 });
        var root = document.RootElement;
        var limit = ReplyLimit(provider, root);
        bool nativeStudio = provider == AiProvider.LmStudio && root.TryGetProperty("output", out _);
        string? answer = provider switch
        {
            AiProvider.LmStudio when nativeStudio => string.Join("\n", root.GetProperty("output").EnumerateArray()
                .Where(x => x.GetProperty("type").GetString() == "message")
                .Select(x => x.GetProperty("content").GetString())),
            AiProvider.Claude => string.Join("\n", root.GetProperty("content").EnumerateArray()
                .Where(x => x.TryGetProperty("type", out var t) && t.GetString() == "text")
                .Select(x => x.GetProperty("text").GetString())),
            // A filtered candidate can arrive without any content.
            AiProvider.Gemini when limit == AiReplyLimit.ContentFilter &&
                !(First(root, "candidates").TryGetProperty("content", out var filtered) &&
                  filtered.ValueKind == JsonValueKind.Object && filtered.TryGetProperty("parts", out _)) => null,
            AiProvider.Gemini => string.Join("\n", root.GetProperty("candidates")[0]
                .GetProperty("content").GetProperty("parts").EnumerateArray()
                .Where(x => x.TryGetProperty("text", out _) &&
                    !(x.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True))
                .Select(x => x.GetProperty("text").GetString())),
            _ when limit == AiReplyLimit.ContentFilter =>
                root.GetProperty("choices")[0].TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.Object && message.TryGetProperty("content", out var text) &&
                text.ValueKind == JsonValueKind.String ? text.GetString() : null,
            _ => root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
        };
        if (limit == AiReplyLimit.ContentFilter && string.IsNullOrWhiteSpace(answer))
            throw new AssistantException(AssistantFailure.ContentFilter);
        if (string.IsNullOrWhiteSpace(answer)) throw new InvalidDataException("No text response.");
        root.TryGetProperty(nativeStudio ? "stats" : provider == AiProvider.Gemini ? "usageMetadata" : "usage", out var usage);
        int? Count(string name) => usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var n) && n >= 0 ? n : null;
        AiReply reply = provider switch
        {
            AiProvider.Gemini => new(answer, Count("promptTokenCount"), Count("candidatesTokenCount")),
            AiProvider.LmStudio when nativeStudio => new(answer, Count("input_tokens"), Count("total_output_tokens")),
            AiProvider.Claude => new(answer, Count("input_tokens"), Count("output_tokens")),
            _ => new(answer, Count("prompt_tokens"), Count("completion_tokens"))
        };
        return reply with { Limit = limit };
    }

    // The native LM Studio API documents no stop reason, so its replies carry no limit.
    private static AiReplyLimit? ReplyLimit(AiProvider provider, JsonElement root)
    {
        var (owner, name) = provider switch
        {
            AiProvider.Claude => (root, "stop_reason"),
            AiProvider.Gemini => (First(root, "candidates"), "finishReason"),
            _ => (First(root, "choices"), "finish_reason")
        };
        if (owner.ValueKind != JsonValueKind.Object || !owner.TryGetProperty(name, out var reason) ||
            reason.ValueKind != JsonValueKind.String) return null;
        return reason.GetString() switch
        {
            "length" or "max_tokens" or "model_context_window_exceeded" or "MAX_TOKENS" => AiReplyLimit.Length,
            "content_filter" or "refusal" or "SAFETY" or "RECITATION" or "BLOCKLIST" or "PROHIBITED_CONTENT" or "SPII"
                => AiReplyLimit.ContentFilter,
            _ => null
        };
    }

    private static JsonElement First(JsonElement root, string name) =>
        root.TryGetProperty(name, out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
            ? items[0] : default;
    // Only return a known category. Never display or log a provider error body.
    internal static async Task<AssistantFailure> ClassifyFailureAsync(HttpResponseMessage response, CancellationToken token)
    {
        var fallback = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AssistantFailure.Unauthorized,
            HttpStatusCode.TooManyRequests => AssistantFailure.RateLimit,
            HttpStatusCode.RequestEntityTooLarge => AssistantFailure.Size,
            _ => AssistantFailure.Server
        };
        if ((int)response.StatusCode is not (400 or 401 or 403 or 422 or 429)) return fallback;
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var bytes = new byte[8192];
            var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, token).ConfigureAwait(false);
            var body = System.Text.Encoding.UTF8.GetString(bytes, 0, count).ToLowerInvariant();
            if (body.Contains("context_length_exceeded") || body.Contains("maximum context length") ||
                body.Contains("too many input tokens") || body.Contains("exceeds the maximum number of tokens") ||
                body.Contains("prompt is too long")) return AssistantFailure.ContextLimit;
            if (body.Contains("insufficient_quota") || body.Contains("billing_hard_limit_reached"))
                return AssistantFailure.Quota;
            if (body.Contains("api_key_expired") || body.Contains("expired_api_key") ||
                body.Contains("api key expired") || body.Contains("api key has expired"))
                return AssistantFailure.ExpiredKey;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException) { }
        return fallback;
    }
}
