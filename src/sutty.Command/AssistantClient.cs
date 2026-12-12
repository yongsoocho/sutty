using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace sutty.Command;

public enum AssistantProvider { Ollama, LMStudio, OpenAI, Claude, Gemini }
public enum AssistantFailure { InvalidInput, Consent, Unauthorized, RateLimit, Server, Offline, Timeout, InvalidResponse, Size }
public sealed class AssistantException(AssistantFailure failure) : Exception(failure.ToString())
{
    public AssistantFailure Failure { get; } = failure;
}

public sealed class AssistantClient
{
    public const int MaxQuestion = 16000;
    internal const int MaxRequest = 65536, MaxResponse = 262144;
    private readonly HttpClient client;
    private readonly TimeSpan timeout;
    public static AssistantClient Shared { get; } = new(new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
        MaxResponseHeadersLength = 32, PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ActivityHeadersPropagator = null
    }) { Timeout = Timeout.InfiniteTimeSpan }, TimeSpan.FromSeconds(90));

    internal AssistantClient(HttpClient client, TimeSpan timeout)
    {
        this.client = client;
        this.timeout = timeout;
    }

    public static bool IsLocal(AssistantProvider provider) =>
        provider is AssistantProvider.Ollama or AssistantProvider.LMStudio;

    public async Task<string> AskAsync(AssistantProvider provider, string model, string question,
        string key, bool cloudConfirmed, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool local = IsLocal(provider);
        if (!local && !cloudConfirmed) throw new AssistantException(AssistantFailure.Consent);
        if (string.IsNullOrWhiteSpace(question) || question.Length > MaxQuestion ||
            !Regex.IsMatch(model, @"\A[a-zA-Z0-9][a-zA-Z0-9._:/@+-]{0,159}\z") ||
            (provider == AssistantProvider.Gemini && !Regex.IsMatch(model, @"\A[a-zA-Z0-9._-]+\z")) ||
            (!local && (!Regex.IsMatch(key, @"\A[!-~]{1,1024}\z") ||
                model.Contains(key, StringComparison.Ordinal) || question.Contains(key, StringComparison.Ordinal))))
            throw new AssistantException(AssistantFailure.InvalidInput);

        string url = provider switch
        {
            AssistantProvider.Ollama => "http://127.0.0.1:11434/v1/chat/completions",
            AssistantProvider.LMStudio => "http://127.0.0.1:1234/v1/chat/completions",
            AssistantProvider.OpenAI => "https://api.openai.com/v1/chat/completions",
            AssistantProvider.Claude => "https://api.anthropic.com/v1/messages",
            AssistantProvider.Gemini => $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent",
            _ => throw new AssistantException(AssistantFailure.InvalidInput)
        };
        var messages = new[] { new { role = "user", content = question } };
        object payload = provider switch
        {
            AssistantProvider.Claude => new { model, messages, max_tokens = 2048 },
            AssistantProvider.Gemini => new
            {
                contents = new[] { new { role = "user", parts = new[] { new { text = question } } } },
                generationConfig = new { maxOutputTokens = 2048 }
            },
            AssistantProvider.OpenAI => new { model, messages, max_completion_tokens = 2048, store = false },
            _ => new { model, messages, max_tokens = 2048 }
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        if (bytes.Length > MaxRequest) throw new AssistantException(AssistantFailure.Size);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(bytes) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        switch (provider)
        {
            case AssistantProvider.OpenAI:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                break;
            case AssistantProvider.Claude:
                request.Headers.Add("x-api-key", key);
                request.Headers.Add("anthropic-version", "2023-06-01");
                break;
            case AssistantProvider.Gemini:
                request.Headers.Add("x-goog-api-key", key);
                break;
        }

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
            if (response.Content.Headers.ContentLength > MaxResponse)
                throw new AssistantException(AssistantFailure.Size);
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            var buffer = new byte[MaxResponse + 1];
            int count = 0;
            while (count <= MaxResponse)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(count), deadline.Token).ConfigureAwait(false);
                if (read == 0) break;
                count += read;
            }
            if (count > MaxResponse) throw new AssistantException(AssistantFailure.Size);
            using var json = JsonDocument.Parse(buffer.AsMemory(0, count), new() { MaxDepth = 24 });
            var root = json.RootElement;
            string? answer = provider switch
            {
                AssistantProvider.Claude => string.Join("\n", root.GetProperty("content").EnumerateArray()
                    .Where(p => p.GetProperty("type").GetString() == "text")
                    .Select(p => p.GetProperty("text").GetString())),
                AssistantProvider.Gemini => string.Join("\n", root.GetProperty("candidates")[0]
                    .GetProperty("content").GetProperty("parts").EnumerateArray()
                    .Where(p => p.TryGetProperty("text", out _) &&
                        (!p.TryGetProperty("thought", out var thought) || !thought.GetBoolean()))
                    .Select(p => p.GetProperty("text").GetString())),
                _ => root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()
            };
            deadline.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(answer)) throw new AssistantException(AssistantFailure.InvalidResponse);
            return local ? answer : answer.Replace(key, "[redacted]", StringComparison.Ordinal);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        catch (OperationCanceledException) { throw new AssistantException(AssistantFailure.Timeout); }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        { throw new AssistantException(AssistantFailure.Offline); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        { throw new AssistantException(AssistantFailure.InvalidResponse); }
    }
}
