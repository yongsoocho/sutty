using sutty.Core.Plugins;
using System.Text;
using System.Text.Json;

internal static class AiAssistantSelfTests
{
    public static async Task RunAsync()
    {
        static void Check(bool condition)
        {
            if (!condition) throw new InvalidOperationException("AI assistant contract self-test failed.");
        }
        static void Reject(Action action)
        {
            try { action(); }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("AI assistant accepted invalid input.");
        }
        foreach (var (status, body, expected) in new[]
        {
            (401, "api_key_expired", AssistantFailure.ExpiredKey),
            (401, "invalid_api_key", AssistantFailure.Unauthorized),
            (400, "context_length_exceeded", AssistantFailure.ContextLimit),
            (429, "insufficient_quota", AssistantFailure.Quota),
            (429, "rate_limit_exceeded", AssistantFailure.RateLimit),
            (503, "unavailable", AssistantFailure.Server)
        })
        {
            using var mock = new HttpResponseMessage((System.Net.HttpStatusCode)status)
                { Content = new StringContent(body) };
            Check(await AiAssistantClient.ClassifyFailureAsync(mock, CancellationToken.None) == expected);
        }
        var marker = Guid.NewGuid().ToString("N");
        Check(AiAssistantClient.ContainsApiKey(marker, "model-" + marker));
        Check(AiAssistantClient.ContainsApiKey(marker, "model", "prompt " + marker));
        Check(AiAssistantClient.ContainsApiKey(marker, "model", "prompt",
            [new AiAttachment(marker + ".txt", Encoding.UTF8.GetBytes("ordinary text"))]));
        Check(AiAssistantClient.ContainsApiKey(marker, "model", "prompt",
            [new AiAttachment("note.txt", Encoding.UTF8.GetBytes("content " + marker))]));
        Check(!AiAssistantClient.ContainsApiKey(marker, "model", "ordinary question"));
        Check(!AiAssistantClient.ContainsApiKey("", "model", "ordinary question"));
        var fixtures = new[]
        {
            (AiProvider.Ollama, "127.0.0.1", 11434, """{"choices":[{"message":{"content":"ok"}}]}"""),
            (AiProvider.LmStudio, "127.0.0.1", 1234, """{"choices":[{"message":{"content":"ok"}}]}"""),
            (AiProvider.Vllm, "127.0.0.1", 8000, """{"choices":[{"message":{"content":"ok"}}]}"""),
            (AiProvider.OpenAi, "api.openai.com", 443, """{"choices":[{"message":{"content":"ok"}}]}"""),
            (AiProvider.Claude, "api.anthropic.com", 443, """{"content":[{"type":"text","text":"ok"}]}"""),
            (AiProvider.Gemini, "generativelanguage.googleapis.com", 443, """{"candidates":[{"content":{"parts":[{"text":"ok"}]}}]}""")
        };
        foreach (var (provider, host, port, response) in fixtures)
        {
            var cloud = AiAssistantClient.IsCloud(provider);
            var key = cloud ? "synthetic-key" : "";
            if (cloud) Reject(() => AiAssistantClient.CreateRequest(provider, "model-1", "test", key, false).Dispose());
            using var request = AiAssistantClient.CreateRequest(provider, "model-1", "explicit question", key, cloud);
            Check(request.RequestUri!.Host == host && request.RequestUri.Port == port);
            Check(request.RequestUri.Scheme == (cloud ? "https" : "http"));
            var json = await request.Content!.ReadAsStringAsync();
            Check(json.Contains("explicit question") && !json.Contains("synthetic-key"));
            using var doc = JsonDocument.Parse(json);
            Check(!doc.RootElement.TryGetProperty("tools", out _));
            Check(AiAssistantClient.ParseResponse(provider, Encoding.UTF8.GetBytes(response)) == "ok");
        }
        Reject(() => AiAssistantClient.CreateRequest(AiProvider.Gemini, "../escape", "test", "synthetic-key", true).Dispose());
        Reject(() => AiAssistantClient.CreateRequest(AiProvider.OpenAi, "m", "test", "a\r\nb", true).Dispose());
        Reject(() => AiAssistantClient.CreateRequest(AiProvider.Ollama, "m", new string('a', 16001), "", false).Dispose());
        Reject(() => AiAssistantClient.ParseResponse(AiProvider.Ollama, new byte[AiAssistantClient.MaxResponseBytes + 1]));

        // Reply display: fences become code, everything else stays literal.
        static void Segments(string reply, params AiReplySegment[] expected) =>
            Check(AiReplyText.Split(reply).SequenceEqual(expected));
        Segments("plain *text*\n  second line", new AiReplySegment("plain *text*\n  second line", false));
        Segments("확인:\r\n```bash\r\ndf -h\r\n\r\n  du -sh *\r\n```\r\n끝",
            new("확인:", false), new("df -h\n\n  du -sh *", true, "bash"), new("끝", false));
        Segments("```\nls", new AiReplySegment("ls", true));
        Segments("````md\n```\nx\n```\n````", new AiReplySegment("```\nx\n```", true, "md"));
        Segments("```inline``` text", new AiReplySegment("```inline``` text", false));
        Segments("```\n```", new AiReplySegment("```\n```", false));
        Segments("", new AiReplySegment("", false));
    }
}
