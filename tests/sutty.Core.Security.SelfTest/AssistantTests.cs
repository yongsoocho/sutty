using System.Net;
using System.Text.Json;
using sutty.Core.Plugins;

internal static class AssistantTests
{
    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return send(request, token);
        }
    }

    private static void Check(bool value)
    {
        if (!value) throw new Exception("Assistant contract failed");
    }

    private static async Task Expect(AssistantFailure expected, Func<Task> send)
    {
        try { await send(); }
        catch (AssistantException e) when (e.Failure == expected && e.InnerException == null) { return; }
        throw new Exception($"Expected assistant error {expected}");
    }

    public static async Task RunAsync()
    {
        const string question = "이 오류는?\n\"line\"";
        var key = Guid.NewGuid().ToString("N");
        foreach (var (provider, url) in new[]
        {
            (AiProvider.Ollama, "http://127.0.0.1:11434/v1/chat/completions"),
            (AiProvider.LmStudio, "http://127.0.0.1:1234/v1/chat/completions"),
            (AiProvider.OpenAi, "https://api.openai.com/v1/chat/completions"),
            (AiProvider.Claude, "https://api.anthropic.com/v1/messages"),
            (AiProvider.Gemini, "https://generativelanguage.googleapis.com/v1beta/models/unit:generateContent")
        })
        {
            var handler = new Handler(async (request, token) =>
            {
                Check(request.Method == HttpMethod.Post && request.RequestUri!.AbsoluteUri == url);
                string body = await request.Content!.ReadAsStringAsync(token);
                Check(!body.Contains(key) && !body.Contains("tools"));
                using var parsed = JsonDocument.Parse(body);
                var root = parsed.RootElement;
                var messages = root.GetProperty(provider == AiProvider.Gemini ? "contents" : "messages");
                Check(messages.GetArrayLength() == 1 && messages[0].GetProperty("role").GetString() == "user");
                Check((provider == AiProvider.Gemini
                    ? messages[0].GetProperty("parts")[0].GetProperty("text")
                    : messages[0].GetProperty("content")).GetString() == question);
                var headers = request.Headers;
                Check(provider switch
                {
                    AiProvider.OpenAi => headers.Authorization?.ToString() == "Bearer " + key && !root.GetProperty("store").GetBoolean(),
                    AiProvider.Claude => headers.GetValues("x-api-key").Single() == key && headers.Contains("anthropic-version"),
                    AiProvider.Gemini => headers.GetValues("x-goog-api-key").Single() == key,
                    _ => !headers.ToString().Contains(key)
                });
                string reply = provider switch
                {
                    AiProvider.Gemini => """{"candidates":[{"content":{"parts":[{"thought":true,"text":"omit"},{"text":"<answer>"}]}}]}""",
                    AiProvider.Claude => """{"content":[{"type":"tool_use"},{"type":"text","text":"<answer>"}]}""",
                    _ => """{"choices":[{"message":{"content":"<answer>"}}]}"""
                };
                return new HttpResponseMessage { Content = new StringContent(reply) };
            });
            using var http = new HttpClient(handler);
            bool cloud = AiAssistantClient.IsCloud(provider);
            if (cloud)
                await Expect(AssistantFailure.Consent, () => AiAssistantClient.SendAsync(http, TimeSpan.FromSeconds(5), provider, "unit", question, key, false, default));
            Check(await AiAssistantClient.SendAsync(http, TimeSpan.FromSeconds(5), provider, "unit", question, key, cloud, default) == "<answer>");
            Check(handler.Calls == 1);
        }

        foreach (var (status, body, failure) in new[]
        {
            (401, key, AssistantFailure.Unauthorized), (403, key, AssistantFailure.Unauthorized),
            (429, key, AssistantFailure.RateLimit), (500, key, AssistantFailure.Server),
            (302, "", AssistantFailure.Server), (200, "{", AssistantFailure.InvalidResponse),
            (200, """{"choices":[]}""", AssistantFailure.InvalidResponse),
            (200, new string('x', AiAssistantClient.MaxResponseBytes + 1), AssistantFailure.Size),
            (0, "", AssistantFailure.Offline)
        })
        {
            var handler = new Handler((_, _) => status == 0 ? throw new HttpRequestException(key) :
                Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) }));
            using var http = new HttpClient(handler);
            await Expect(failure, () => AiAssistantClient.SendAsync(http, TimeSpan.FromSeconds(5), AiProvider.OpenAi, "unit", question, key, true, default));
            Check(handler.Calls == 1);
        }

        var delayed = new Handler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new Exception("Delay completed");
        });
        using var slow = new HttpClient(delayed);
        var timeout = TimeSpan.FromMilliseconds(50);
        await Expect(AssistantFailure.InvalidInput, () => AiAssistantClient.SendAsync(slow, timeout, AiProvider.OpenAi, "unit", question + key, key, true, default));
        await Expect(AssistantFailure.InvalidInput, () => AiAssistantClient.SendAsync(slow, timeout, AiProvider.Gemini, "../bad", question, key, true, default));
        await Expect(AssistantFailure.Size, () => AiAssistantClient.SendAsync(slow, timeout, AiProvider.Ollama, "unit", new string('가', 15000), "", false, default));
        Check(delayed.Calls == 0);
        await Expect(AssistantFailure.Timeout, () => AiAssistantClient.SendAsync(slow, timeout, AiProvider.Ollama, "unit", question, "", false, default));
        using var stop = new CancellationTokenSource();
        var pending = AiAssistantClient.SendAsync(slow, TimeSpan.FromSeconds(5), AiProvider.LmStudio, "unit", question, "", false, stop.Token);
        stop.Cancel();
        try { await pending; throw new Exception("Cancellation ignored"); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Check(delayed.Calls == 2);
        Console.WriteLine("Assistant provider, consent, limits, errors and cancellation checks passed.");
    }
}
