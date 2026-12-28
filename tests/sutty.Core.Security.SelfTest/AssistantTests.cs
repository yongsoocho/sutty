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

    private static async Task OpenAiCompletionAsync()
    {
        const AiProvider cloud = AiProvider.OpenAi;
        string[] blocked = ["omni-moderation-latest", "text-moderation-stable", "gpt-image-1",
            "chatgpt-image-latest", "dall-e-3", "text-embedding-3-small", "whisper-1", "tts-1",
            "gpt-4o-mini-tts", "gpt-4o-transcribe", "gpt-5.4-pro", "gpt-5.4-pro-2026-03-05"];
        string[] allowed = [.. AiModel.Presets(cloud), "gpt-future-pro"];
        var catalog = JsonSerializer.SerializeToElement(new { data = blocked.Concat(allowed).Select(id => new { id }) });
        Check(AiAssistantClient.ParseModels(cloud, catalog).Select(m => m.Id).SequenceEqual(allowed));

        string? reason = "stop", content = "answer";
        var handler = new Handler((_, _) => Task.FromResult(new HttpResponseMessage
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                choices = new[] { new { finish_reason = reason, message = new { content } } }
            }))
        }));
        using var client = new HttpClient(handler);
        Task<AiReply> Send(string id, AiProvider provider = cloud) => AiAssistantClient.SendAsync(
            client, TimeSpan.FromSeconds(5), provider, id, "question", "mock-key", true, default);
        foreach (var id in blocked)
            await Expect(AssistantFailure.IncompatibleModel, () => Send(id));
        Check(handler.Calls == 0);
        foreach (var id in allowed)
            Check((await Send(id)).HistoryTurn("question") == new AiTurn("question", "answer"));
        foreach (var value in new[] { "length", "content_filter", "unknown", null })
        {
            reason = value;
            var reply = await Send("future-model");
            AiReplyLimit? expected = value switch
            {
                "length" => AiReplyLimit.Length,
                "content_filter" => AiReplyLimit.ContentFilter,
                _ => null
            };
            Check(reply.Text == content && reply.Limit == expected);
            Check((reply.HistoryTurn("question") == null) == (expected != null));
        }
        reason = "content_filter";
        foreach (var provider in new[] { AiProvider.Ollama, AiProvider.LmStudio, AiProvider.Vllm })
        {
            reason = "stop"; // Local servers may name any model.
            Check((await Send("gpt-5.4-pro", provider)).Limit == null);
            reason = "length";
            var partial = await Send("local-model", provider);
            Check(partial.Text == content && partial.Limit == AiReplyLimit.Length && partial.HistoryTurn("question") == null);
        }
        reason = "content_filter";
        content = null;
        await Expect(AssistantFailure.ContentFilter, () => Send("gpt-test"));
        reason = "stop";
        await Expect(AssistantFailure.InvalidResponse, () => Send("gpt-test"));
    }

    private static async Task StopReasonsAsync()
    {
        const string claude = """{"content":[{"type":"text","text":"part"}],"stop_reason":"REASON"}""";
        const string gemini = """{"candidates":[{"content":{"parts":[{"text":"part"}]},"finishReason":"REASON"}]}""";
        async Task<AiReply> Send(AiProvider provider, string body)
        {
            using var client = new HttpClient(new Handler((_, _) =>
                Task.FromResult(new HttpResponseMessage { Content = new StringContent(body) })));
            return await AiAssistantClient.SendAsync(
                client, TimeSpan.FromSeconds(5), provider, "unit", "question", "mock-key", true, default);
        }

        foreach (var (provider, template, reason, limit) in new (AiProvider, string, string, AiReplyLimit?)[]
        {
            (AiProvider.Claude, claude, "end_turn", null),
            (AiProvider.Claude, claude, "max_tokens", AiReplyLimit.Length),
            (AiProvider.Claude, claude, "model_context_window_exceeded", AiReplyLimit.Length),
            (AiProvider.Claude, claude, "refusal", AiReplyLimit.ContentFilter),
            (AiProvider.Gemini, gemini, "STOP", null),
            (AiProvider.Gemini, gemini, "MAX_TOKENS", AiReplyLimit.Length),
            (AiProvider.Gemini, gemini, "SAFETY", AiReplyLimit.ContentFilter),
        })
        {
            var reply = await Send(provider, template.Replace("REASON", reason));
            Check(reply.Text == "part" && reply.Limit == limit && (reply.HistoryTurn("question") == null) == (limit != null));
        }
        // A blocked answer names the filter instead of an invalid response.
        await Expect(AssistantFailure.ContentFilter, () => Send(AiProvider.Claude, """{"content":[],"stop_reason":"refusal"}"""));
        await Expect(AssistantFailure.ContentFilter, () => Send(AiProvider.Gemini, """{"candidates":[{"finishReason":"SAFETY"}]}"""));
        await Expect(AssistantFailure.InvalidResponse, () => Send(AiProvider.Gemini, """{"candidates":[{"finishReason":"MAX_TOKENS"}]}"""));
    }

    public static async Task RunAsync()
    {
        await ChatAsync();
        await OpenAiCompletionAsync();
        await StopReasonsAsync();
        await CatalogAndFilesAsync();
        await VllmAsync();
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
            Check((await AiAssistantClient.SendAsync(http, TimeSpan.FromSeconds(5), provider, "unit", question, key, cloud, default)).Text == "<answer>");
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
        // A failed local request is reported as it is. It is never sent to a cloud provider instead.
        foreach (var provider in new[] { AiProvider.Ollama, AiProvider.LmStudio, AiProvider.Vllm })
        {
            var refused = new Handler((request, _) =>
            {
                Check(request.RequestUri!.IsLoopback);
                throw new HttpRequestException("refused");
            });
            using var local = new HttpClient(refused);
            await Expect(AssistantFailure.Offline, () => AiAssistantClient.SendAsync(local, TimeSpan.FromSeconds(5), provider, "unit", question, "", false, default));
            Check(refused.Calls == 1);
            try
            {
                await AiAssistantClient.ListModelsAsync(local, provider, "", false, default);
                throw new Exception("Model listing succeeded");
            }
            catch (HttpRequestException) { }
            Check(refused.Calls == 2);
        }
        Console.WriteLine("Assistant provider, consent, limits, errors and cancellation checks passed.");
    }

    private static async Task VllmAsync()
    {
        const AiProvider vllm = AiProvider.Vllm;
        foreach (var (typed, expected) in new (string?, string?)[]
        {
            ("http://127.0.0.1:8000", "http://127.0.0.1:8000"), (" http://gpu.lan:8000/ ", "http://gpu.lan:8000"),
            ("http://gpu.lan:8000/v1", "http://gpu.lan:8000"), ("http://gpu.lan:8000/v1//", "http://gpu.lan:8000"),
            ("https://gpu.lan/team/vllm/v1/", "https://gpu.lan/team/vllm"), ("https://gpu.lan/team/v1beta", "https://gpu.lan/team/v1beta"),
            ("localhost:8000", "http://localhost:8000"), ("http://[::1]:8000/v1", "http://[::1]:8000"),
            ("", null), (null, null), ("http://", null), ("ftp://gpu.lan", null), ("file:///c:/v1", null),
            ("http://name:pass@gpu.lan", null), ("http://gpu.lan/?key=1", null), ("http://gpu.lan/#v1", null),
        })
            Check(AiAssistantClient.NormalizeServer(typed) == expected);

        // The real client, against a server on this PC: it asks that server only, with a key only when there is one.
        var key = Guid.NewGuid().ToString("N");
        using var other = new HttpListener();
        using var server = new HttpListener();
        var ports = new[] { FreePort(), FreePort() };
        other.Prefixes.Add($"http://localhost:{ports[0]}/");
        server.Prefixes.Add($"http://localhost:{ports[1]}/");
        other.Start();
        server.Start();
        var strayed = other.GetContextAsync();
        var address = $"http://localhost:{ports[1]}/gpu/v1/";
        async Task<(string Path, string? Auth, string Body)> Answer(int status, string body)
        {
            var context = await server.GetContextAsync().WaitAsync(TimeSpan.FromSeconds(10));
            using var reader = new StreamReader(context.Request.InputStream);
            var seen = (context.Request.RawUrl!, context.Request.Headers["Authorization"], await reader.ReadToEndAsync());
            context.Response.StatusCode = status;
            if (status is 302 or 307) context.Response.RedirectLocation = $"http://localhost:{ports[0]}/v1/models";
            await context.Response.OutputStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes(body));
            context.Response.Close();
            return seen;
        }
        foreach (var secret in new[] { "", key })
        {
            var expected = secret.Length == 0 ? null : "Bearer " + key;
            var served = Answer(200, """{"data":[{"id":"Qwen/Qwen3-8B"},{"id":"bge-embed"}]}""");
            var models = await AiAssistantClient.ListModelsAsync(vllm, secret, false, default, address);
            Check(models.Single().Id == "Qwen/Qwen3-8B" && await served is ("/gpu/v1/models", var auth, "") && auth == expected);

            AiTurn[] history = [new("before", "previous")];
            served = Answer(200, """{"choices":[{"finish_reason":"stop","message":{"content":"KEY ok"}}],"usage":{"prompt_tokens":3,"completion_tokens":2}}"""
                .Replace("KEY", secret.Length == 0 ? "no" : key));
            var reply = await AiAssistantClient.AskAsync(vllm, "typed/model", "now", secret, false, default, AiEffort.Default, history, null, address);
            var (path, sent, body) = await served;
            Check(reply == new AiReply(secret.Length == 0 ? "no ok" : "[redacted] ok", 3, 2));
            Check(path == "/gpu/v1/chat/completions" && sent == expected && !body.Contains(key));
            using var json = JsonDocument.Parse(body);
            Check(json.RootElement.GetProperty("model").GetString() == "typed/model" && !json.RootElement.TryGetProperty("reasoning_effort", out _));
            Check(json.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("content").GetString())
                .SequenceEqual(["before", "previous", "now"]));
        }
        Task Ask(string? to = null, CancellationToken token = default) =>
            AiAssistantClient.AskAsync(vllm, "unit", "now", key, false, token, AiEffort.Default, [], null, to ?? address);
        foreach (var (status, failure) in new[]
                 { (401, AssistantFailure.Unauthorized), (404, AssistantFailure.Server), (302, AssistantFailure.Server), (307, AssistantFailure.Server) })
        {
            var refused = Answer(status, "");
            await Expect(failure, () => Ask());
            await refused;
            refused = Answer(status, "");
            await Expect(failure, () => AiAssistantClient.ListModelsAsync(vllm, key, false, default, address));
            await refused;
        }
        // Not even a redirect, or a server that is gone, takes the request and its key anywhere else.
        await Expect(AssistantFailure.Offline, () => Ask($"http://localhost:{FreePort()}"));
        await Expect(AssistantFailure.InvalidInput, () => Ask("not an address"));
        Check(!strayed.IsCompleted);

        using var slow = new HttpClient(new Handler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new Exception("Delay completed");
        }));
        await Expect(AssistantFailure.Timeout, () => AiAssistantClient.SendAsync(slow, TimeSpan.FromMilliseconds(50), vllm, "unit", "now", "", false, default));
        using var stop = new CancellationTokenSource();
        var pending = AiAssistantClient.SendAsync(slow, TimeSpan.FromSeconds(5), vllm, "unit", "now", "", false, stop.Token);
        stop.Cancel();
        try { await pending; throw new Exception("Cancellation ignored"); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }

        // Local-only keeps the address on this PC as well.
        var original = Environment.GetEnvironmentVariable("SUTTY_AI_LOCAL_ONLY");
        try
        {
            Environment.SetEnvironmentVariable("SUTTY_AI_LOCAL_ONLY", "1");
            await Expect(AssistantFailure.Consent, () => Ask("http://192.0.2.1:8000"));
            await Expect(AssistantFailure.Consent, () => AiAssistantClient.ListModelsAsync(vllm, key, false, default, "http://192.0.2.1:8000"));
            var served = Answer(200, """{"choices":[{"message":{"content":"ok"}}]}""");
            await Ask();
            await served;
        }
        finally { Environment.SetEnvironmentVariable("SUTTY_AI_LOCAL_ONLY", original); }
        other.Stop();
        try { await strayed; } catch (Exception error) when (error is HttpListenerException or ObjectDisposedException) { }
        Console.WriteLine("vLLM address, optional key, redirect, failure and local-only checks passed.");
    }

    private static int FreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static async Task ChatAsync()
    {
        var key = Guid.NewGuid().ToString("N");
        byte[] png = [137, 80, 78, 71, 13, 10, 26, 10, 255, 254];
        var encoded = Convert.ToBase64String(png);
        AiTurn[] history = [new("before", "previous")];
        foreach (var provider in Enum.GetValues<AiProvider>())
        {
            var handler = new Handler(async (request, token) =>
            {
                var json = await request.Content!.ReadAsStringAsync(token);
                Check(!json.Contains(key));
                using var payload = JsonDocument.Parse(json);
                var root = payload.RootElement;
                if (provider == AiProvider.LmStudio)
                {
                    Check(request.RequestUri!.AbsolutePath == "/api/v1/chat" && !root.GetProperty("store").GetBoolean());
                    Check(root.GetProperty("reasoning").GetString() == "high");
                    var input = root.GetProperty("input");
                    Check(input[0].GetProperty("content").GetString()!.Contains("previous"));
                    Check(input[1].GetProperty("content").GetString() == "now");
                    Check(input[2].GetProperty("data_url").GetString() == "data:image/png;base64," + encoded);
                    return new HttpResponseMessage { Content = new StringContent(
                        """{"output":[{"type":"reasoning","content":"omit"},{"type":"message","content":"ok"}],"stats":{"input_tokens":21,"total_output_tokens":8}}""") };
                }
                bool gemini = provider == AiProvider.Gemini;
                var messages = root.GetProperty(gemini ? "contents" : "messages");
                Check(messages.GetArrayLength() == 3 && messages[0].GetProperty("role").GetString() == "user");
                Check(messages[1].GetProperty("role").GetString() == (gemini ? "model" : "assistant"));
                Check(messages[1].ToString().Contains("previous") && !messages[0].ToString().Contains("image"));
                var parts = messages[2].GetProperty(gemini ? "parts" : "content");
                Check(parts[0].GetProperty("text").GetString() == "now");
                string response;
                if (gemini)
                {
                    Check(parts[1].GetProperty("inlineData").GetProperty("data").GetString() == encoded);
                    Check(root.GetProperty("generationConfig").GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString() == "HIGH");
                    response = """{"candidates":[{"content":{"parts":[{"text":"ok"}]}}],"usageMetadata":{"promptTokenCount":21,"candidatesTokenCount":8}}""";
                }
                else if (provider == AiProvider.Claude)
                {
                    Check(parts[1].GetProperty("source").GetProperty("data").GetString() == encoded);
                    Check(root.GetProperty("output_config").GetProperty("effort").GetString() == "high");
                    response = """{"content":[{"type":"text","text":"ok"}],"usage":{"input_tokens":21,"output_tokens":8}}""";
                }
                else
                {
                    Check(parts[1].GetProperty("image_url").GetProperty("url").GetString() == "data:image/png;base64," + encoded);
                    Check(root.GetProperty("reasoning_effort").GetString() == "high");
                    response = """{"choices":[{"message":{"content":"ok"}}],"usage":{"prompt_tokens":21,"completion_tokens":8}}""";
                }
                return new HttpResponseMessage { Content = new StringContent(response) };
            });
            using var client = new HttpClient(handler);
            Task<AiReply> Send(bool approved, AiTurn[] turns, byte[] image) =>
                AiAssistantClient.SendAsync(client, TimeSpan.FromSeconds(3), provider, "test", "now", key,
                    approved, default, AiEffort.High, turns, [new AiAttachment("terminal.png", image)]);
            if (AiAssistantClient.IsCloud(provider))
            {
                await Expect(AssistantFailure.Consent, () => Send(false, history, png));
                await Expect(AssistantFailure.InvalidInput, () => Send(true, [new("old", key)], png));
            }
            await Expect(AssistantFailure.Size, () => Send(true, [new("old", new string('x', AiAssistantClient.MaxHistoryChars))], png));
            Check(await Send(true, history, png) == new AiReply("ok", 21, 8));
            Check(handler.Calls == 1);
        }
    }

    private static async Task CatalogAndFilesAsync()
    {
        var key = Guid.NewGuid().ToString("N");
        var log = new AiAttachment("error.log", "테스트 오류"u8.ToArray());
        var pdf = new AiAttachment("sample.pdf", "%PDF-test"u8.ToArray());
        var jpeg = new AiAttachment("test.jpg", [255, 216, 255, 1]);
        Check(AiModel.Levels(AiProvider.OpenAi, "gpt-6.3-astra").Contains(AiEffort.Max));
        Check(!AiModel.Levels(AiProvider.OpenAi, "gpt-6.3-astra").Contains(AiEffort.None));
        Check(AiModel.Levels(AiProvider.OpenAi, "gpt-6-luna").Contains(AiEffort.None));
        Check(!AiModel.Levels(AiProvider.Gemini, "gemini-4-carbon").Contains(AiEffort.XHigh));
        Check(AiModel.Levels(AiProvider.Gemini, "gemini-4-hydrogen").Contains(AiEffort.XHigh));
        foreach (var provider in Enum.GetValues<AiProvider>())
        {
            var cloud = AiAssistantClient.IsCloud(provider);
            var handler = new Handler((request, _) =>
            {
                Check(request.Headers.ToString().Contains(key) == (cloud || provider == AiProvider.Vllm) && !request.RequestUri!.ToString().Contains(key));
                string json = provider switch
                {
                    AiProvider.Gemini => """{"models":[{"name":"models/gemini-4-neon","supportedGenerationMethods":["generateContent"]},{"name":"models/unused","supportedGenerationMethods":[]}]}""",
                    AiProvider.Claude => """{"data":[{"id":"claude-unit","capabilities":{"effort":{"high":{"supported":true}}}}]}""",
                    AiProvider.LmStudio => """{"models":[{"type":"llm","key":"unit","capabilities":{"reasoning":{"allowed_options":["off","on"]}}}]}""",
                    AiProvider.Ollama when request.Method == HttpMethod.Post => """{"thinking":{"values":[false,true]}}""",
                    AiProvider.Ollama => """{"data":[{"id":"local:latest"}]}""",
                    AiProvider.Vllm => """{"object":"list","data":[{"id":"Qwen/Qwen3-8B","object":"model","max_model_len":4096}]}""",
                    _ => """{"data":[{"id":"gpt-6.3-astra"},{"id":"gpt-image-1"}]}"""
                };
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json) });
            });
            using var client = new HttpClient(handler);
            if (cloud)
            {
                await Expect(AssistantFailure.Consent, () =>
                    AiAssistantClient.ListModelsAsync(client, provider, key, false, default));
                var original = Environment.GetEnvironmentVariable("SUTTY_AI_LOCAL_ONLY");
                try
                {
                    Environment.SetEnvironmentVariable("SUTTY_AI_LOCAL_ONLY", "1");
                    await Expect(AssistantFailure.Consent, () =>
                        AiAssistantClient.ListModelsAsync(client, provider, key, true, default));
                    await Expect(AssistantFailure.Consent, () => AiAssistantClient.SendAsync(client,
                        TimeSpan.FromSeconds(5), provider, "unit", "question", key, true, default));
                }
                finally { Environment.SetEnvironmentVariable("SUTTY_AI_LOCAL_ONLY", original); }
                Check(handler.Calls == 0);
            }
            var model = (await AiAssistantClient.ListModelsAsync(client, provider, key, cloud, default)).Single();
            // vLLM does not say whether a model can reason, so nothing is offered for it.
            Check(provider == AiProvider.Vllm ? model.Efforts.Single() == AiEffort.Default
                : model.Efforts.Contains(cloud ? AiEffort.High : AiEffort.On));
            using var request = AiAssistantClient.CreateRequest(provider, model.Id, "question", key, cloud,
                attachments: cloud ? [log, jpeg, pdf] : [log, jpeg]);
            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var parts = provider == AiProvider.Gemini ? doc.RootElement.GetProperty("contents")[0].GetProperty("parts")
                : doc.RootElement.GetProperty("messages")[0].GetProperty("content");
            Check(parts[0].GetProperty("text").GetString()!.Contains("테스트 오류"));
            Check(parts[1].ToString().Contains("image/jpeg") && parts.GetArrayLength() == (cloud ? 3 : 2));
            if (cloud) Check(parts[2].ToString().Contains("application/pdf"));
        }
        try { _ = new AiAttachment("bad.bin", [0, 3]); throw new Exception("Binary accepted"); }
        catch (InvalidDataException) { }
        try { _ = new AiAttachment("big.png", new byte[AiAssistantClient.MaxImageBytes + 1]); throw new Exception("Oversize accepted"); }
        catch (InvalidDataException) { }
        try { AiAttachment.Validate(Enumerable.Repeat(log, 7).ToArray(), AiProvider.OpenAi); throw new Exception("Too many"); }
        catch (InvalidDataException) { }
        using var empty = new HttpClient(new Handler((_, _) => throw new Exception("Unexpected send")));
        await Expect(AssistantFailure.InvalidInput, () => AiAssistantClient.SendAsync(empty, TimeSpan.FromSeconds(2),
            AiProvider.OpenAi, "model", "ask", key, true, default, attachments: [new AiAttachment("test.txt", System.Text.Encoding.UTF8.GetBytes(key))]));
    }
}
