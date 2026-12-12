using System.Net;
using System.Text.Json;
using sutty.Command;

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
            (AssistantProvider.Ollama, "http://127.0.0.1:11434/v1/chat/completions"),
            (AssistantProvider.LMStudio, "http://127.0.0.1:1234/v1/chat/completions"),
            (AssistantProvider.OpenAI, "https://api.openai.com/v1/chat/completions"),
            (AssistantProvider.Claude, "https://api.anthropic.com/v1/messages"),
            (AssistantProvider.Gemini, "https://generativelanguage.googleapis.com/v1beta/models/unit:generateContent")
        })
        {
            var handler = new Handler(async (request, token) =>
            {
                Check(request.Method == HttpMethod.Post && request.RequestUri!.AbsoluteUri == url);
                string body = await request.Content!.ReadAsStringAsync(token);
                Check(!body.Contains(key) && !body.Contains("tools"));
                using var parsed = JsonDocument.Parse(body);
                var root = parsed.RootElement;
                var messages = root.GetProperty(provider == AssistantProvider.Gemini ? "contents" : "messages");
                Check(messages.GetArrayLength() == 1 && messages[0].GetProperty("role").GetString() == "user");
                Check((provider == AssistantProvider.Gemini
                    ? messages[0].GetProperty("parts")[0].GetProperty("text")
                    : messages[0].GetProperty("content")).GetString() == question);
                var headers = request.Headers;
                Check(provider switch
                {
                    AssistantProvider.OpenAI => headers.Authorization?.ToString() == "Bearer " + key && !root.GetProperty("store").GetBoolean(),
                    AssistantProvider.Claude => headers.GetValues("x-api-key").Single() == key && headers.Contains("anthropic-version"),
                    AssistantProvider.Gemini => headers.GetValues("x-goog-api-key").Single() == key,
                    _ => !headers.ToString().Contains(key)
                });
                string reply = provider switch
                {
                    AssistantProvider.Gemini => """{"candidates":[{"content":{"parts":[{"thought":true,"text":"omit"},{"text":"<answer>"}]}}]}""",
                    AssistantProvider.Claude => """{"content":[{"type":"tool_use"},{"type":"text","text":"<answer>"}]}""",
                    _ => """{"choices":[{"message":{"content":"<answer>"}}]}"""
                };
                return new HttpResponseMessage { Content = new StringContent(reply) };
            });
            using var http = new HttpClient(handler);
            var client = new AssistantClient(http, TimeSpan.FromSeconds(5));
            bool cloud = !AssistantClient.IsLocal(provider);
            if (cloud)
                await Expect(AssistantFailure.Consent, () => client.AskAsync(provider, "unit", question, key, false, default));
            Check(await client.AskAsync(provider, "unit", question, key, cloud, default) == "<answer>");
            Check(handler.Calls == 1);
        }

        foreach (var (status, body, failure) in new[]
        {
            (401, key, AssistantFailure.Unauthorized), (403, key, AssistantFailure.Unauthorized),
            (429, key, AssistantFailure.RateLimit), (500, key, AssistantFailure.Server),
            (302, "", AssistantFailure.Server), (200, "{", AssistantFailure.InvalidResponse),
            (200, """{"choices":[]}""", AssistantFailure.InvalidResponse),
            (200, new string('x', AssistantClient.MaxResponse + 1), AssistantFailure.Size),
            (0, "", AssistantFailure.Offline)
        })
        {
            var handler = new Handler((_, _) => status == 0 ? throw new HttpRequestException(key) :
                Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) }));
            using var http = new HttpClient(handler);
            var client = new AssistantClient(http, TimeSpan.FromSeconds(5));
            await Expect(failure, () => client.AskAsync(AssistantProvider.OpenAI, "unit", question, key, true, default));
            Check(handler.Calls == 1);
        }

        var delayed = new Handler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new Exception("Delay completed");
        });
        using var slow = new HttpClient(delayed);
        var timed = new AssistantClient(slow, TimeSpan.FromMilliseconds(50));
        await Expect(AssistantFailure.InvalidInput, () => timed.AskAsync(AssistantProvider.OpenAI, "unit", question + key, key, true, default));
        await Expect(AssistantFailure.InvalidInput, () => timed.AskAsync(AssistantProvider.Gemini, "../bad", question, key, true, default));
        await Expect(AssistantFailure.Size, () => timed.AskAsync(AssistantProvider.Ollama, "unit", new string('가', 15000), "", false, default));
        Check(delayed.Calls == 0);
        await Expect(AssistantFailure.Timeout, () => timed.AskAsync(AssistantProvider.Ollama, "unit", question, "", false, default));
        using var stop = new CancellationTokenSource();
        var pending = new AssistantClient(slow, TimeSpan.FromSeconds(5))
            .AskAsync(AssistantProvider.LMStudio, "unit", question, "", false, stop.Token);
        stop.Cancel();
        try { await pending; throw new Exception("Cancellation ignored"); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        Check(delayed.Calls == 2);
        Console.WriteLine("Assistant provider, consent, limits, errors and cancellation checks passed.");
    }
}
