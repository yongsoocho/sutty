using System.Net.Http.Headers;
using System.Net;
using System.Text.Json;

namespace sutty.Core.Plugins;

// The caller supplies reviewed content. No terminal, filesystem or command-runner access.
public enum AiProvider { Ollama, LmStudio, OpenAi, Claude, Gemini }
public enum AiEffort { Default, Low, Medium, High }
public sealed record AiTurn(string Question, string Answer);
public sealed record AiReply(string Text, int? InputTokens, int? OutputTokens);

public enum AssistantFailure { InvalidInput, Consent, Unauthorized, RateLimit, Server, Offline, Timeout, InvalidResponse, Size }
public sealed class AssistantException(AssistantFailure failure) : Exception(failure.ToString())
{
    public AssistantFailure Failure { get; } = failure;
}

public static class AiAssistantClient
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
    public static bool IsCloud(AiProvider provider) =>
        provider is AiProvider.OpenAi or AiProvider.Claude or AiProvider.Gemini;

    public static HttpRequestMessage CreateRequest(AiProvider provider, string model, string prompt,
        string apiKey, bool cloudApproved, AiEffort effort = AiEffort.Default,
        IReadOnlyList<AiTurn>? history = null, byte[]? png = null)
    {
        if (!Enum.IsDefined(provider)) throw new ArgumentException("Unknown provider.");
        if (IsCloud(provider) && !cloudApproved) throw new InvalidOperationException("Cloud approval required.");
        if (string.IsNullOrWhiteSpace(model) || model.Length > 128 ||
            model.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-' or ':' or '/')))
            throw new ArgumentException("Invalid model ID.");
        if (provider == AiProvider.Gemini && model.Contains('/'))
            throw new ArgumentException("Use the Gemini model ID without a path.");
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > MaxPromptChars)
            throw new ArgumentException("Invalid prompt length.");
        if (!IsCloud(provider)) apiKey = "";
        if (apiKey.Length > 4096 || apiKey.Any(c => c <= 32 || c >= 127) ||
            (IsCloud(provider) && (apiKey.Length == 0 || model.Contains(apiKey, StringComparison.Ordinal) || prompt.Contains(apiKey, StringComparison.Ordinal))))
            throw new ArgumentException("Invalid API key.");

        if (!Enum.IsDefined(effort)) throw new ArgumentException("Invalid reasoning effort.");
        history ??= [];
        if (history.Count > MaxTurns || history.Sum(t => (long)t.Question.Length + t.Answer.Length) > MaxHistoryChars ||
            png is { Length: > MaxImageBytes })
            throw new InvalidDataException("Context too large.");
        if (png != null && !png.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]))
            throw new ArgumentException("Expected a PNG.");
        if (IsCloud(provider) && history.Any(t => t.Question.Contains(apiKey) || t.Answer.Contains(apiKey)))
            throw new ArgumentException("Invalid API key.");
        var url = provider switch
        {
            AiProvider.Ollama => "http://127.0.0.1:11434/v1/chat/completions",
            AiProvider.LmStudio => "http://127.0.0.1:1234/v1/chat/completions",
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
        var parts = new List<object> { gemini ? new { text = prompt } : new { type = "text", text = prompt } };
        if (png != null)
            parts.Add(provider switch
            {
                AiProvider.Claude => new { type = "image", source = new { type = "base64", media_type = "image/png", data = png } },
                AiProvider.Gemini => new { inlineData = new { mimeType = "image/png", data = png } },
                _ => new { type = "image_url", image_url = new { url = "data:image/png;base64," + Convert.ToBase64String(png) } }
            });
        object content = png == null ? prompt : parts;
        messages.Add(gemini ? new { role = "user", parts } : new { role = "user", content });

        var level = effort.ToString().ToLowerInvariant();
        int limit = effort == AiEffort.Default ? 2048 : 8192;
        var body = new Dictionary<string, object>();
        if (gemini)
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
        if (bytes.Length > MaxRequest + (history.Count > 0 ? 196608 : 0) + (png != null ? 5 * 1024 * 1024 : 0))
            throw new InvalidDataException("Request too large.");
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        if (provider == AiProvider.Claude)
        {
            request.Headers.Add("x-api-key", apiKey);
            request.Headers.Add("anthropic-version", "2023-06-01");
        }
        else if (provider == AiProvider.Gemini)
            request.Headers.Add("x-goog-api-key", apiKey);
        else if (apiKey.Length > 0)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        return request;
    }

    public static Task<AiReply> AskAsync(AiProvider provider, string model, string prompt,
        string apiKey, bool cloudApproved, CancellationToken cancellationToken,
        AiEffort effort, IReadOnlyList<AiTurn> history, byte[]? png) =>
        SendAsync(Shared, TimeSpan.FromSeconds(90), provider, model, prompt, apiKey, cloudApproved,
            cancellationToken, effort, history, png);

    internal static async Task<AiReply> SendAsync(HttpClient client, TimeSpan timeout, AiProvider provider,
        string model, string question, string key, bool cloudConfirmed, CancellationToken token,
        AiEffort effort = AiEffort.Default, IReadOnlyList<AiTurn>? history = null, byte[]? png = null)
    {
        token.ThrowIfCancellationRequested();
        if (IsCloud(provider) && !cloudConfirmed) throw new AssistantException(AssistantFailure.Consent);
        HttpRequestMessage message;
        try { message = CreateRequest(provider, model, question, key, cloudConfirmed, effort, history, png); }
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
                throw new AssistantException(response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AssistantFailure.Unauthorized,
                    HttpStatusCode.TooManyRequests => AssistantFailure.RateLimit,
                    _ => AssistantFailure.Server
                });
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
            return IsCloud(provider) ? answer with { Text = answer.Text.Replace(key, "[redacted]", StringComparison.Ordinal) } : answer;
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
        string? answer = provider switch
        {
            AiProvider.Claude => string.Join("\n", root.GetProperty("content").EnumerateArray()
                .Where(x => x.TryGetProperty("type", out var t) && t.GetString() == "text")
                .Select(x => x.GetProperty("text").GetString())),
            AiProvider.Gemini => string.Join("\n", root.GetProperty("candidates")[0]
                .GetProperty("content").GetProperty("parts").EnumerateArray()
                .Where(x => x.TryGetProperty("text", out _) &&
                    !(x.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True))
                .Select(x => x.GetProperty("text").GetString())),
            _ => root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
        };
        if (string.IsNullOrWhiteSpace(answer)) throw new InvalidDataException("No text response.");
        root.TryGetProperty(provider == AiProvider.Gemini ? "usageMetadata" : "usage", out var usage);
        int? Count(string name) => usage.ValueKind == JsonValueKind.Object &&
            usage.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number &&
            value.TryGetInt32(out var n) && n >= 0 ? n : null;
        return provider switch
        {
            AiProvider.Gemini => new(answer, Count("promptTokenCount"), Count("candidatesTokenCount")),
            AiProvider.Claude => new(answer, Count("input_tokens"), Count("output_tokens")),
            _ => new(answer, Count("prompt_tokens"), Count("completion_tokens"))
        };
    }
}
