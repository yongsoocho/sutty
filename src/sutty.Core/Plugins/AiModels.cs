using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace sutty.Core.Plugins;

public enum AiEffort { Default, None, On, Minimal, Low, Medium, High, XHigh, Max }

public sealed record AiModel(string Id, AiEffort[] Efforts)
{
    public static string[] Presets(AiProvider provider) => provider switch
    {
        AiProvider.OpenAi => ["gpt-6.3-astra", "gpt-6.2-sol", "gpt-6.1-terra", "gpt-6-luna"],
        AiProvider.Claude => ["claude-sonnet-5-5", "claude-opus-5-5", "claude-fable-5-2", "claude-haiku-5-5"],
        AiProvider.Gemini => ["gemini-4-hydrogen", "gemini-4-neon", "gemini-4-carbon", "gemini-4-argon", "gemini-3.8-flash"],
        _ => []
    };

    public static AiEffort[] Levels(AiProvider provider, string id)
    {
        var basic = new[] { AiEffort.Default, AiEffort.Low, AiEffort.Medium, AiEffort.High };
        if (provider == AiProvider.OpenAi)
        {
            if (id.StartsWith("gpt-6.", StringComparison.Ordinal) || id.StartsWith("gpt-6-", StringComparison.Ordinal))
                return id.Contains("terra") || id.Contains("luna")
                    ? [AiEffort.Default, AiEffort.None, .. basic.Skip(1), AiEffort.XHigh, AiEffort.Max]
                    : [.. basic, AiEffort.XHigh, AiEffort.Max];
            if (id.StartsWith("gpt-5.4", StringComparison.Ordinal) || id.StartsWith("gpt-5.5", StringComparison.Ordinal))
                return [AiEffort.Default, AiEffort.None, .. basic.Skip(1), AiEffort.XHigh];
        }
        if (provider == AiProvider.Claude && Presets(provider).Contains(id))
            return [.. basic, AiEffort.XHigh, AiEffort.Max];
        if (provider == AiProvider.Gemini)
        {
            if (id is "gemini-4-neon" or "gemini-4-hydrogen") return [.. basic, AiEffort.XHigh];
            if (id is "gemini-4-carbon" or "gemini-4-argon" or "gemini-3.8-flash" or "gemini-3.7-flash" or "gemini-3.1-pro-preview")
                return basic;
            if (id is "gemini-3.6-flash" or "gemini-3.5-flash-lite" or "gemini-3.1-flash-lite")
                return [AiEffort.Default, AiEffort.Minimal, .. basic.Skip(1)];
        }
        return [AiEffort.Default];
    }
}

public static partial class AiAssistantClient
{
    public static Task<AiModel[]> ListModelsAsync(AiProvider provider, string key, bool cloudConfirmed, CancellationToken token,
        string? server = null) => ListModelsAsync(Shared, provider, key, cloudConfirmed, token, server);

    // Only an explicit refresh can initiate discovery. Never forward a cloud key to loopback.
    internal static async Task<AiModel[]> ListModelsAsync(HttpClient client, AiProvider provider,
        string key, bool cloudConfirmed, CancellationToken token, string? server = null)
    {
        token.ThrowIfCancellationRequested();
        if (IsCloud(provider) && (!cloudConfirmed || LocalOnly)) throw new AssistantException(AssistantFailure.Consent);
        var url = provider switch
        {
            AiProvider.OpenAi => "https://api.openai.com/v1/models",
            AiProvider.Claude => "https://api.anthropic.com/v1/models?limit=100",
            AiProvider.Gemini => "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000",
            AiProvider.LmStudio => "http://127.0.0.1:1234/api/v1/models",
            AiProvider.Ollama => "http://127.0.0.1:11434/v1/models",
            AiProvider.Vllm => VllmUrl(server, "/v1/models"),
            _ => throw new ArgumentException()
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        Authenticate(request, provider, key);
        using var document = await ModelDocumentAsync(client, request, timeout.Token).ConfigureAwait(false);
        var models = ParseModels(provider, document.RootElement);
        if (provider == AiProvider.Ollama)
        {
            foreach (var model in models.Take(32).ToArray())
            {
                using var show = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:11434/api/show")
                {
                    Content = JsonContent.Create(new { model = model.Id })
                };
                try
                {
                    using var details = await ModelDocumentAsync(client, show, timeout.Token).ConfigureAwait(false);
                    if (details.RootElement.TryGetProperty("thinking", out var thinking) &&
                        thinking.TryGetProperty("values", out var values))
                        models[models.IndexOf(model)] = model with { Efforts = LocalLevels(values) };
                }
                catch (Exception error) when (error is AssistantException or JsonException or HttpRequestException)
                { /* Older runtimes can list models without advertising thinking capabilities. */ }
            }
        }
        return models.Where(m => !UsesKey(provider) || key.Length == 0 || !m.Id.Contains(key, StringComparison.Ordinal)).ToArray();
    }

    private static async Task<JsonDocument> ModelDocumentAsync(HttpClient client, HttpRequestMessage request, CancellationToken token)
    {
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new AssistantException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? AssistantFailure.Unauthorized : AssistantFailure.Server);
        await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, token).ConfigureAwait(false);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false),
            new JsonDocumentOptions { MaxDepth = 32 });
    }

    private static AiEffort[] LocalLevels(JsonElement values)
    {
        var options = new List<AiEffort> { AiEffort.Default };
        foreach (var value in values.EnumerateArray())
        {
            string level = value.ToString().ToLowerInvariant() switch
            {
                "false" or "off" => "none",
                "true" => "on",
                var name => name
            };
            if (Enum.TryParse<AiEffort>(level, true, out var effort) && Enum.IsDefined(effort))
                options.Add(effort);
        }
        return options.Distinct().ToArray();
    }

    // The catalog has additional discovery filters. Keep unfamiliar manual IDs usable.
    private static bool IncompatibleOpenAiModel(string model)
    {
        var id = model.ToLowerInvariant();
        return id == "gpt-5.4-pro" ||
            (id.StartsWith("gpt-5.4-pro-", StringComparison.Ordinal) &&
             DateOnly.TryParseExact(id["gpt-5.4-pro-".Length..], "yyyy-MM-dd",
                 System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)) ||
            id.StartsWith("omni-moderation", StringComparison.Ordinal) ||
            id.StartsWith("text-moderation", StringComparison.Ordinal) ||
            id.StartsWith("dall-e", StringComparison.Ordinal) ||
            id.StartsWith("whisper", StringComparison.Ordinal) ||
            id.StartsWith("tts-", StringComparison.Ordinal) ||
            id.Contains("embedding") || id.Contains("-image") ||
            id.Contains("-transcribe") || id.Contains("-tts");
    }

    internal static List<AiModel> ParseModels(AiProvider provider, JsonElement root)
    {
        var result = new List<AiModel>();
        var list = root.GetProperty(provider is AiProvider.Gemini or AiProvider.LmStudio ? "models" : "data");
        foreach (var item in list.EnumerateArray())
        {
            var field = provider switch { AiProvider.Gemini => "name", AiProvider.LmStudio => "key", _ => "id" };
            if (!item.TryGetProperty(field, out var prop) || prop.GetString() is not string id) continue;
            if (provider == AiProvider.Gemini)
            {
                if (id.StartsWith("models/", StringComparison.Ordinal)) id = id[7..];
                if (item.TryGetProperty("supportedGenerationMethods", out var methods) &&
                    !methods.EnumerateArray().Any(x => x.GetString() == "generateContent")) continue;
            }
            if (!ValidModel(provider, id) || id.Contains("embed", StringComparison.OrdinalIgnoreCase)) continue;
            if (provider == AiProvider.OpenAi && (IncompatibleOpenAiModel(id) || !id.StartsWith("gpt-") && !id.StartsWith('o') ||
                new[] { "realtime", "audio", "image", "transcribe", "tts", "codex", "search-api" }.Any(id.Contains))) continue;
            if (provider == AiProvider.LmStudio && item.TryGetProperty("type", out var type) && type.GetString() != "llm") continue;
            var levels = AiModel.Levels(provider, id);
            if (item.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Object)
            {
                if (provider == AiProvider.LmStudio && caps.TryGetProperty("reasoning", out var reasoning) &&
                    reasoning.TryGetProperty("allowed_options", out var options)) levels = LocalLevels(options);
                if (provider == AiProvider.Claude && caps.TryGetProperty("effort", out var effort) &&
                    effort.ValueKind == JsonValueKind.Object)
                    levels = Enum.GetValues<AiEffort>().Where(e => e == AiEffort.Default ||
                        effort.TryGetProperty(e.ToString().ToLowerInvariant(), out var choice) &&
                        choice.TryGetProperty("supported", out var supported) && supported.ValueKind == JsonValueKind.True).ToArray();
            }
            result.Add(new(id, levels));
        }
        var presets = AiModel.Presets(provider);
        return result.DistinctBy(x => x.Id).OrderBy(x => presets.Contains(x.Id) ? Array.IndexOf(presets, x.Id) : int.MaxValue)
            .ThenByDescending(x => x.Id, StringComparer.Ordinal).Take(256).ToList();
    }
}
