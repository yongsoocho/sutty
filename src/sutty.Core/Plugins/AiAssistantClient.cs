using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace sutty.Core.Plugins;

// First-party, text-only assistant. No session, terminal, filesystem or command-runner dependency.
public enum AiProvider { Ollama, LmStudio, OpenAi, Claude, Gemini }

public static class AiAssistantClient
{
    public const int MaxPromptChars = 16000;
    public const int MaxResponseBytes = 1024 * 1024;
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
        if (apiKey.Length > 4096 || apiKey.Any(c => c <= 32 || c >= 127) ||
            (IsCloud(provider) && apiKey.Length == 0))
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
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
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

    public static async Task<string> AskAsync(AiProvider provider, string model, string prompt,
        string apiKey, bool cloudApproved, CancellationToken cancellationToken)
    {
        using var request = CreateRequest(provider, model, prompt, apiKey, cloudApproved);
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = IsCloud(provider)
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(90));
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException("AI HTTP request failed.", null, response.StatusCode);
        if (response.Content.Headers.ContentLength > MaxResponseBytes)
            throw new InvalidDataException("Response too large.");
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var data = new MemoryStream();
        var buffer = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false);
            if (read == 0) break;
            if (data.Length + read > MaxResponseBytes) throw new InvalidDataException("Response too large.");
            data.Write(buffer, 0, read);
        }
        return ParseResponse(provider, data.ToArray());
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
