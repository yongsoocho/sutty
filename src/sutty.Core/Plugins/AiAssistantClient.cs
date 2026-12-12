using System.Net.Http.Headers;
using System.Net;
using System.Text.Json;

namespace sutty.Core.Plugins;

// First-party, text-only assistant. No session, terminal, filesystem or command-runner dependency.
public enum AiProvider { Ollama, LmStudio, OpenAi, Claude, Gemini }

public enum AssistantFailure { InvalidInput, Consent, Unauthorized, RateLimit, Server, Offline, Timeout, InvalidResponse, Size }
public sealed class AssistantException(AssistantFailure failure) : Exception(failure.ToString())
{
    public AssistantFailure Failure { get; } = failure;
}

public static class AiAssistantClient
{
    public const int MaxPromptChars = 16000;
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
        string apiKey, bool cloudApproved)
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
        var messages = new[] { new { role = "user", content = prompt } };
        object body = provider switch
        {
            AiProvider.Claude => new { model, messages, max_tokens = 2048 },
            AiProvider.Gemini => new
            {
                contents = new[] { new { role = "user", parts = new[] { new { text = prompt } } } },
                generationConfig = new { maxOutputTokens = 2048 }
            },
            AiProvider.OpenAi => new { model, messages, max_completion_tokens = 2048, store = false, stream = false },
            _ => new { model, messages, max_tokens = 2048, stream = false }
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(body);
        if (bytes.Length > MaxRequest) throw new InvalidDataException("Request too large.");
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

    public static Task<string> AskAsync(AiProvider provider, string model, string prompt,
        string apiKey, bool cloudApproved, CancellationToken cancellationToken) =>
        SendAsync(Shared, TimeSpan.FromSeconds(90), provider, model, prompt, apiKey, cloudApproved, cancellationToken);

    internal static async Task<string> SendAsync(HttpClient client, TimeSpan timeout, AiProvider provider,
        string model, string question, string key, bool cloudConfirmed, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (IsCloud(provider) && !cloudConfirmed) throw new AssistantException(AssistantFailure.Consent);
        HttpRequestMessage message;
        try { message = CreateRequest(provider, model, question, key, cloudConfirmed); }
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
            var answer = ParseResponse(provider, buffer[..count]);
            deadline.Token.ThrowIfCancellationRequested();
            return IsCloud(provider) ? answer.Replace(key, "[redacted]", StringComparison.Ordinal) : answer;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (OperationCanceledException) { throw new AssistantException(AssistantFailure.Timeout); }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        { throw new AssistantException(AssistantFailure.Offline); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        { throw new AssistantException(AssistantFailure.InvalidResponse); }
    }

    public static string ParseResponse(AiProvider provider, byte[] utf8)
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
        return !string.IsNullOrWhiteSpace(answer) ? answer : throw new InvalidDataException("No text response.");
    }
}
