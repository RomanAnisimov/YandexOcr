using System.Net;
using System.Text;
using System.Text.Json;

static class SberTests
{
    private const string Key = "test-authorization-key";
    private const string Token = "test-access-token";
    private const string Scope = "GIGACHAT_API_PERS";
    private static readonly byte[] Png = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1];

    public static async Task RunAsync()
    {
        await TestListModelsAsync();
        await File.WriteAllBytesAsync("sber.png", Png);
        await File.WriteAllTextAsync("sber-sber.txt", "legacy");
        await TestModelAsync("GigaChat-2-Max", "sber-sber-max.txt");
        await TestModelAsync("GigaChat-2-Pro", "sber-sber-pro.txt", useDefaultModel: true);
        Check(await File.ReadAllTextAsync("sber-sber-max.txt") == "Первая строка,\n[неразборчиво]. GigaChat-2-Max",
            "Pro overwrote the Max result.");
        await TestModelAsync("GigaChat-2-Max", "sber-sber-max.txt");
        Check(await File.ReadAllTextAsync("sber-sber-pro.txt") == "Первая строка,\n[неразборчиво]. GigaChat-2-Pro"
            && await File.ReadAllTextAsync("sber-sber.txt") == "legacy",
            "Max overwrote the Pro or legacy result.");
        await TestModelAsync("GigaChat-3-Ultra", "sber-sber-ultra.txt");
        Check(await File.ReadAllTextAsync("sber-sber-pro.txt") == "Первая строка,\n[неразборчиво]. GigaChat-2-Pro"
            && await File.ReadAllTextAsync("sber-sber-max.txt") == "Первая строка,\n[неразборчиво]. GigaChat-2-Max"
            && await File.ReadAllTextAsync("sber-sber.txt") == "legacy",
            "Ultra overwrote the Pro, Max, or legacy result.");
        await TestModelAsync("GigaChat-3-Pro", "sber-sber-3-pro.txt");
        Check(await File.ReadAllTextAsync("sber-sber-pro.txt") == "Первая строка,\n[неразборчиво]. GigaChat-2-Pro"
            && await File.ReadAllTextAsync("sber-sber-max.txt") == "Первая строка,\n[неразборчиво]. GigaChat-2-Max"
            && await File.ReadAllTextAsync("sber-sber-ultra.txt") == "Первая строка,\n[неразборчиво]. GigaChat-3-Ultra"
            && await File.ReadAllTextAsync("sber-sber.txt") == "legacy",
            "3-Pro overwrote another model or legacy result.");
        await TestModelAsync("GigaChat-2-Pro", "sber-sber-pro.txt");
        await TestModelAsync("GigaChat-2-Max", "sber-sber-max.txt");
        Check(await File.ReadAllTextAsync("sber-sber-ultra.txt") == "Первая строка,\n[неразборчиво]. GigaChat-3-Ultra",
            "Pro or Max overwrote the Ultra result.");
        await TestModelAsync("GigaChat-3-Ultra", "sber-sber-ultra.txt");
        Check(await File.ReadAllTextAsync("sber-sber-3-pro.txt") == "Первая строка,\n[неразборчиво]. GigaChat-3-Pro",
            "An existing model overwrote the 3-Pro result.");
        await TestSettingsAsync();

        await TestFailureAsync("GigaChat-3-Pro", 2, HttpStatusCode.BadRequest, "recognition", 3);
        foreach (var modelId in new[] { "GigaChat-2-Pro", "GigaChat-2-Max", "GigaChat-3-Ultra", "GigaChat-3-Pro" })
        {
            await TestFailureAsync(modelId, 0, HttpStatusCode.Unauthorized, "authentication", 1);
            await TestFailureAsync(modelId, 1, HttpStatusCode.BadRequest, "image upload", 2);
            await TestFailureAsync(modelId, 2, HttpStatusCode.Forbidden, "recognition", 3);
            await TestInvalidResponseAsync(modelId, 0, "{}", "access_token");
            await TestInvalidResponseAsync(modelId, 1, "not json", "not valid JSON");
            await TestInvalidResponseAsync(modelId, 2, """{"choices":[]}""", "recognized text");
            await TestInvalidResponseAsync(modelId, 2, """{"choices":[{"finish_reason":"length","message":{"content":"partial"}}]}""", "truncated");
            await TestInvalidResponseAsync(modelId, 2, """{"choices":[{"message":{"content":"test-access-token"}}]}""", "not saved");
        }

        var unused = new SberHandler((_, _) => throw new Exception("Unexpected request."));
        using var unusedClient = new HttpClient(unused);
        try
        {
            _ = new SberGigaChatOcrService(unusedClient, Key, Scope, "unsupported");
            throw new Exception("Invalid model was accepted.");
        }
        catch (ArgumentException ex)
        {
            Check(ex.ParamName == "modelId", "Wrong invalid-model error.");
        }
        var noRequestService = new SberGigaChatOcrService(unusedClient, Key, Scope);
        await File.WriteAllTextAsync("not-image.txt", "not an image");
        try
        {
            await noRequestService.RecognizeAsync("not-image.txt", new SberChatSettings(0.1));
            throw new Exception("Invalid image was accepted.");
        }
        catch (InvalidOperationException ex)
        {
            Check(ex.Message.Contains("Unsupported image format"), "Wrong invalid-image error.");
        }
        Check(unused.Count == 0, "Invalid image sent a request.");
    }

    private static async Task TestListModelsAsync()
    {
        var filesBefore = Directory.GetFiles(".");
        var handler = new SberHandler(async (request, index) =>
        {
            if (index == 0)
            {
                Check(request.Method == HttpMethod.Post
                    && request.RequestUri!.ToString() == "https://ngw.devices.sberbank.ru:9443/api/v2/oauth"
                    && request.Headers.Authorization!.ToString() == $"Basic {Key}"
                    && Guid.TryParse(request.Headers.GetValues("RqUID").Single(), out _)
                    && request.Headers.Accept.Any(value => value.MediaType == "application/json")
                    && request.Content!.Headers.ContentType!.MediaType == "application/x-www-form-urlencoded"
                    && await request.Content.ReadAsStringAsync() == $"scope={Scope}", "Wrong model-list OAuth request.");
                return Json("""{"access_token":"test-access-token"}""");
            }
            Check(index == 1 && request.Method == HttpMethod.Get
                && request.RequestUri!.ToString() == "https://api.giga.chat/v1/models"
                && request.Headers.Authorization!.ToString() == $"Bearer {Token}"
                && request.Content is null, "Wrong model-list request.");
            return Json("""{"data":[{"id":"model-a","name":"First model","type":"chat"},{"id":"model-b"}]}""");
        });
        using (var client = new HttpClient(handler))
        {
            var models = await new SberGigaChatOcrService(client, Key, Scope).ListModelsAsync();
            Check(handler.Count == 2 && models.Count == 2
                && models[0] == ("model-a", "First model", "chat")
                && models[1] == ("model-b", null, null), "Model list was not parsed correctly.");
        }

        var displayHandler = new SberHandler((_, index) => Task.FromResult(Json(index == 0
            ? """{"access_token":"test-access-token"}"""
            : """{"data":[{"id":"model-a","name":"First model","type":"chat"},{"id":"model-b"}]}""")));
        using (var client = new HttpClient(displayHandler))
            Check(await SberModelListing.FormatAsync(new SberGigaChatOcrService(client, Key, Scope))
                == string.Join(Environment.NewLine, "Model ID: model-a", "Model name: First model", "Model type: chat", "Model ID: model-b"),
                "Model listing display omitted or changed fields.");

        var emptyHandler = new SberHandler((_, index) => Task.FromResult(Json(index == 0
            ? """{"access_token":"test-access-token"}""" : """{"data":[]}""")));
        using (var client = new HttpClient(emptyHandler))
            Check(await SberModelListing.FormatAsync(new SberGigaChatOcrService(client, Key, Scope)) == "No models returned.",
                "Empty model list was not handled.");

        foreach (var (index, status) in new[] { (0, HttpStatusCode.Unauthorized), (1, HttpStatusCode.BadRequest) })
        {
            var failureHandler = new SberHandler((_, requestIndex) => Task.FromResult(requestIndex == index
                ? new HttpResponseMessage(status) { Content = new StringContent($"{Key} {Token}") }
                : Json("""{"access_token":"test-access-token"}""")));
            using var client = new HttpClient(failureHandler);
            try
            {
                await new SberGigaChatOcrService(client, Key, Scope).ListModelsAsync();
                throw new Exception("Model-list HTTP failure was accepted.");
            }
            catch (HttpRequestException ex)
            {
                Check(ex.StatusCode == status && ex.Message.Contains($"HTTP {(int)status}")
                    && !ex.Message.Contains(Key) && !ex.Message.Contains(Token), "Unsafe or incorrect model-list error.");
            }
            Check(failureHandler.Count == index + 1, "Model-list failure was retried.");
        }

        foreach (var (index, response, expected) in new[]
        {
            (0, "not json", "not valid JSON"), (0, "{}", "access_token"),
            (1, "not json", "not valid JSON"), (1, "{}", "model list"),
            (1, """{"data":null}""", "model list"), (1, """{"data":[{}]}""", "model ID")
        })
        {
            var invalidHandler = new SberHandler((_, requestIndex) => Task.FromResult(Json(requestIndex == index
                ? response : """{"access_token":"test-access-token"}""")));
            using var client = new HttpClient(invalidHandler);
            try
            {
                await new SberGigaChatOcrService(client, Key, Scope).ListModelsAsync();
                throw new Exception("Invalid model-list response was accepted.");
            }
            catch (InvalidOperationException ex)
            {
                Check(ex.Message.Contains(expected) && !ex.Message.Contains(Key) && !ex.Message.Contains(Token),
                    "Unsafe or incorrect model-list response error.");
            }
        }

        const string clientSecret = "test-client-secret";
        var encodedKey = Convert.ToBase64String(Encoding.UTF8.GetBytes($"client-id:{clientSecret}"));
        foreach (var (field, credential) in new[]
        {
            ("id", encodedKey), ("name", Token), ("type", clientSecret)
        })
        {
            var credentialHandler = new SberHandler((_, index) => Task.FromResult(Json(index == 0
                ? """{"access_token":"test-access-token"}"""
                : JsonSerializer.Serialize(new { data = new[] { new Dictionary<string, string> { ["id"] = "model", [field] = credential } } }))));
            using var client = new HttpClient(credentialHandler);
            try
            {
                await new SberGigaChatOcrService(client, encodedKey, Scope).ListModelsAsync();
                throw new Exception("Credential-bearing model list was accepted.");
            }
            catch (InvalidOperationException ex)
            {
                Check(ex.Message.Contains("not displayed") && !ex.Message.Contains(encodedKey)
                    && !ex.Message.Contains(Token) && !ex.Message.Contains(clientSecret), "Model-list credential leaked.");
            }
        }
        var sensitiveError = $"{encodedKey} {Token} {clientSecret}";
        foreach (var error in new Exception[]
                 { new HttpRequestException(sensitiveError), new IOException(sensitiveError), new OperationCanceledException(sensitiveError) })
        {
            var networkHandler = new SberHandler((_, _) => throw error);
            using var client = new HttpClient(networkHandler);
            try
            {
                await new SberGigaChatOcrService(client, encodedKey, Scope).ListModelsAsync();
                throw new Exception("Network failure was accepted.");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
            {
                Check(!ex.Message.Contains(encodedKey) && !ex.Message.Contains(Token) && !ex.Message.Contains(clientSecret),
                    "Network error leaked credentials.");
            }
        }
        Check(Directory.GetFiles(".").SequenceEqual(filesBefore), "Model listing saved a file.");
    }

    private static async Task TestSettingsAsync()
    {
        using var config = JsonDocument.Parse("""
            {"SberModels":{
              "GigaChat-2-Pro":{"Temperature":0.1,"TopP":null,"MaxTokens":null,"RepetitionPenalty":null},
              "GigaChat-2-Max":{"Temperature":0.2,"TopP":0,"MaxTokens":64},
              "GigaChat-3-Ultra":{"Temperature":0.3,"TopP":1,"RepetitionPenalty":1.7},
              "GigaChat-3-Pro":{"Temperature":0.4,"MaxTokens":2147483647,"RepetitionPenalty":4}
            }}
            """);
        foreach (var (model, output, expected) in new[]
        {
            ("GigaChat-2-Pro", "sber-sber-pro.txt", new SberChatSettings(0.1)),
            ("GigaChat-2-Max", "sber-sber-max.txt", new SberChatSettings(0.2, TopP: 0, MaxTokens: 64)),
            ("GigaChat-3-Ultra", "sber-sber-ultra.txt", new SberChatSettings(0.3, TopP: 1, RepetitionPenalty: 1.7)),
            ("GigaChat-3-Pro", "sber-sber-3-pro.txt", new SberChatSettings(0.4, MaxTokens: int.MaxValue, RepetitionPenalty: 4))
        })
        {
            var settings = SberChatSettings.Load(config.RootElement, model);
            Check(settings == expected, $"Wrong settings loaded for {model}.");
            await TestModelAsync(model, output, settings: settings);
        }
        await TestModelAsync("GigaChat-2-Pro", "sber-sber-pro.txt", settings: new SberChatSettings(0.1, MaxTokens: 64));
        await TestModelAsync("GigaChat-2-Pro", "sber-sber-pro.txt", settings: new SberChatSettings(0.1, RepetitionPenalty: 1));
        await TestModelAsync("GigaChat-2-Pro", "sber-sber-pro.txt", settings: new SberChatSettings(0.1, TopP: 0.5));

        foreach (var json in new[]
        {
            "{}", """{"SberModels":{}}""", """{"SberModels":{"GigaChat-3-Pro":null}}""",
            """{"SberModels":{"GigaChat-3-Pro":{}}}""",
            """{"SberModels":{"GigaChat-3-Pro":{"Temperature":null}}}""",
            """{"SberModels":{"GigaChat-3-Pro":{"Temperature":"0.1"}}}""",
            """{"SberModels":{"GigaChat-3-Pro":{"Temperature":0}}}""",
            """{"SberModels":{"GigaChat-3-Pro":{"Temperature":-0.1}}}""",
            """{"SberModels":{"GigaChat-3-Pro":{"Temperature":1e999}}}"""
        })
        {
            using var invalid = JsonDocument.Parse(json);
            try
            {
                SberChatSettings.Load(invalid.RootElement, "GigaChat-3-Pro");
                throw new Exception("Invalid Sber settings were accepted.");
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Check(ex.Message.Contains("SberModels:GigaChat-3-Pro"), "Sber settings error lacks its model path.");
            }
        }

        foreach (var (field, value) in new[]
        {
            ("TopP", "-0.01"), ("TopP", "1.01"), ("TopP", "1e999"), ("TopP", "\"0.5\""), ("TopP", "true"),
            ("MaxTokens", "0"), ("MaxTokens", "-1"), ("MaxTokens", "1.5"), ("MaxTokens", "2147483648"),
            ("MaxTokens", "\"64\""), ("MaxTokens", "{}"),
            ("RepetitionPenalty", "0"), ("RepetitionPenalty", "-1"), ("RepetitionPenalty", "1e999"),
            ("RepetitionPenalty", "\"1\""), ("RepetitionPenalty", "false")
        })
        {
            using var invalid = JsonDocument.Parse("{\"SberModels\":{\"GigaChat-3-Pro\":{\"Temperature\":0.1,\""
                + field + "\":" + value + "}}}");
            try
            {
                SberChatSettings.Load(invalid.RootElement, "GigaChat-3-Pro");
                throw new Exception($"Invalid {field} was accepted: {value}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                Check(ex.Message.Contains($"SberModels:GigaChat-3-Pro:{field}"), "Sber settings error lacks its field path.");
            }
        }

        var handler = new SberHandler((_, _) => throw new Exception("Invalid settings sent a request."));
        using var client = new HttpClient(handler);
        var service = new SberGigaChatOcrService(client, Key, Scope, "GigaChat-3-Pro");
        foreach (var (settings, field) in new[]
        {
            (new SberChatSettings(0), "Temperature"),
            (new SberChatSettings(-0.1, TopP: 0.5), "Temperature"),
            (new SberChatSettings(double.NaN), "Temperature"),
            (new SberChatSettings(double.PositiveInfinity), "Temperature"),
            (new SberChatSettings(0.1, TopP: -0.01), "TopP"),
            (new SberChatSettings(0.1, TopP: 1.01), "TopP"),
            (new SberChatSettings(0.1, TopP: double.NaN), "TopP"),
            (new SberChatSettings(0.1, TopP: double.PositiveInfinity), "TopP"),
            (new SberChatSettings(0.1, MaxTokens: 0), "MaxTokens"),
            (new SberChatSettings(0.1, MaxTokens: -1), "MaxTokens"),
            (new SberChatSettings(0.1, RepetitionPenalty: 0), "RepetitionPenalty"),
            (new SberChatSettings(0.1, RepetitionPenalty: -1), "RepetitionPenalty"),
            (new SberChatSettings(0.1, RepetitionPenalty: double.NaN), "RepetitionPenalty"),
            (new SberChatSettings(0.1, RepetitionPenalty: double.NegativeInfinity), "RepetitionPenalty")
        })
        {
            try
            {
                await service.RecognizeAsync("sber.png", settings);
                throw new Exception($"Invalid Sber {field} was accepted.");
            }
            catch (ArgumentOutOfRangeException ex)
            {
                Check(ex.Message.Contains($"SberModels:GigaChat-3-Pro:{field}"), "Wrong settings error.");
            }
        }
        Check(handler.Count == 0, "Invalid Sber settings sent a request.");
    }

    private static async Task TestModelAsync(string modelId, string outputFile, bool useDefaultModel = false, SberChatSettings? settings = null)
    {
        settings ??= new SberChatSettings(0.1);
        var text = $"Первая строка,\n[неразборчиво]. {modelId}";
        var handler = new SberHandler(async (request, index) =>
        {
            Check(request.Method == HttpMethod.Post, "Expected POST.");
            if (index == 0)
            {
                Check(request.RequestUri!.ToString() == "https://ngw.devices.sberbank.ru:9443/api/v2/oauth", "Wrong OAuth URL.");
                Check(request.Headers.Authorization!.ToString() == $"Basic {Key}", "Wrong OAuth authorization.");
                var id = request.Headers.GetValues("RqUID").Single();
                Check(Guid.TryParse(id, out _) && id[14] == '4', "RqUID must be a version 4 UUID.");
                Check(request.Headers.Accept.Any(value => value.MediaType == "application/json"), "Missing OAuth Accept.");
                Check(request.Content!.Headers.ContentType!.MediaType == "application/x-www-form-urlencoded"
                    && await request.Content.ReadAsStringAsync() == $"scope={Scope}", "Wrong OAuth scope.");
                return Json("""{"access_token":"test-access-token"}""");
            }
            Check(request.Headers.Authorization!.ToString() == $"Bearer {Token}", "Wrong bearer token.");
            if (index == 1)
            {
                Check(request.RequestUri!.ToString() == "https://api.giga.chat/v1/files", "Wrong upload URL.");
                var parts = ((MultipartFormDataContent)request.Content!).ToArray();
                var purpose = parts.Single(part => part.Headers.ContentDisposition!.Name!.Trim('"') == "purpose");
                var file = parts.Single(part => part.Headers.ContentDisposition!.Name!.Trim('"') == "file");
                Check(await purpose.ReadAsStringAsync() == "general"
                    && file.Headers.ContentType!.MediaType == "image/png"
                    && file.Headers.ContentDisposition!.FileName!.Trim('"') == "sber.png"
                    && (await file.ReadAsByteArrayAsync()).SequenceEqual(Png), "Wrong upload parts.");
                return Json("""{"id":"image-id"}""");
            }
            Check(index == 2 && request.RequestUri!.ToString() == "https://api.giga.chat/v1/chat/completions",
                "Wrong recognition request.");
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = json.RootElement;
            var message = root.GetProperty("messages")[0];
            const string prompt = """
                You are a handwriting transcription engine, not a text generator.

                Your task is to transcribe ONLY the handwritten text
                that is directly visible in the provided image.

                STRICT RULES:
                1. Never invent, guess, or reconstruct missing words.
                2. Never complete partially visible sentences.
                3. Never use context to predict unreadable text.
                4. Never correct spelling, grammar, or punctuation.
                5. Preserve the original text exactly as written.
                6. If a word is unclear, write [неразборчиво].
                7. If an entire line is unreadable, write [неразборчиво].
                8. If no handwritten text is visible, return an empty string.
                9. Do not add explanations, comments, or interpretations.
                10. Accuracy is more important than completeness.

                IMPORTANT:
                It is better to omit unreadable text than to invent text.

                Return ONLY the transcription.
                """;
            Check(root.GetProperty("model").GetString() == modelId
                && message.GetProperty("role").GetString() == "user"
                && message.GetProperty("content").GetString() == prompt
                && message.GetProperty("attachments")[0].GetString() == "image-id", "Wrong recognition payload.");
            Check(root.TryGetProperty("temperature", out var temperature) == (settings.TopP is null)
                && (settings.TopP is not null || temperature.GetDouble() == settings.Temperature),
                "Incorrect temperature presence or value.");
            Check(root.TryGetProperty("top_p", out var topP) == settings.TopP.HasValue
                && (!settings.TopP.HasValue || topP.GetDouble() == settings.TopP.Value),
                "Incorrect top_p presence or value.");
            Check(root.TryGetProperty("max_tokens", out var maxTokens) == settings.MaxTokens.HasValue
                && (!settings.MaxTokens.HasValue || maxTokens.GetInt32() == settings.MaxTokens.Value),
                "Incorrect max_tokens presence or value.");
            Check(root.TryGetProperty("repetition_penalty", out var repetitionPenalty) == settings.RepetitionPenalty.HasValue
                && (!settings.RepetitionPenalty.HasValue || repetitionPenalty.GetDouble() == settings.RepetitionPenalty.Value),
                "Incorrect repetition_penalty presence or value.");
            Check(root.EnumerateObject().Count() == 3 + (settings.MaxTokens.HasValue ? 1 : 0)
                + (settings.RepetitionPenalty.HasValue ? 1 : 0), "Unexpected recognition payload fields.");
            return Json(JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = text }, finish_reason = "stop" } } }));
        });
        using (var client = new HttpClient(handler))
        {
            var service = useDefaultModel
                ? new SberGigaChatOcrService(client, Key, Scope)
                : new SberGigaChatOcrService(client, Key, Scope, modelId);
            Check(await service.RecognizeAsync("sber.png", settings) == text && handler.Count == 3, "Recognition failed.");
            Check((await File.ReadAllBytesAsync(outputFile)).SequenceEqual(new UTF8Encoding(false).GetBytes(text)),
                "Transcription was not saved as UTF-8.");
        }
    }

    private static async Task TestFailureAsync(string modelId, int failureIndex, HttpStatusCode status, string stage, int expectedRequests)
    {
        var handler = new SberHandler((_, index) => Task.FromResult(index == failureIndex
            ? new HttpResponseMessage(status) { Content = new StringContent($"{Key} {Token}") }
            : Json(index == 0 ? """{"access_token":"test-access-token"}""" : """{"id":"image-id"}""")));
        using var client = new HttpClient(handler);
        var service = new SberGigaChatOcrService(client, Key, Scope, modelId);
        await File.WriteAllBytesAsync("failure.png", Png);
        try
        {
            await service.RecognizeAsync("failure.png", new SberChatSettings(0.1));
            throw new Exception("API failure was accepted.");
        }
        catch (HttpRequestException ex)
        {
            Check(ex.StatusCode == status && ex.Message.Contains(stage) && ex.Message.Contains($"HTTP {(int)status}")
                && !ex.Message.Contains(Key) && !ex.Message.Contains(Token), "Incorrect or unsafe API error.");
        }
        Check(handler.Count == expectedRequests && !File.Exists("failure-sber-pro.txt")
            && !File.Exists("failure-sber-max.txt") && !File.Exists("failure-sber-ultra.txt")
            && !File.Exists("failure-sber-3-pro.txt"), "Failure was retried or saved.");
    }

    private static async Task TestInvalidResponseAsync(string modelId, int failureIndex, string response, string expectedMessage)
    {
        var handler = new SberHandler((_, index) => Task.FromResult(Json(index == failureIndex ? response
            : index == 0 ? """{"access_token":"test-access-token"}""" : """{"id":"image-id"}""")));
        using var client = new HttpClient(handler);
        var service = new SberGigaChatOcrService(client, Key, Scope, modelId);
        try
        {
            await service.RecognizeAsync("failure.png", new SberChatSettings(0.1));
            throw new Exception("Invalid API response was accepted.");
        }
        catch (InvalidOperationException ex)
        {
            Check(ex.Message.Contains(expectedMessage), "Unexpected invalid-response error.");
        }
        Check(handler.Count == failureIndex + 1 && !File.Exists("failure-sber-pro.txt")
            && !File.Exists("failure-sber-max.txt") && !File.Exists("failure-sber-ultra.txt")
            && !File.Exists("failure-sber-3-pro.txt"), "Invalid response was saved.");
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private sealed class SberHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public int Count { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, Count++);
    }
}
