using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

var originalDirectory = Environment.CurrentDirectory;
var tempDirectory = Path.Combine(Path.GetTempPath(), $"YandexOcrTests-{Guid.NewGuid():N}");
Directory.CreateDirectory(tempDirectory);
try
{
    Environment.CurrentDirectory = tempDirectory;
    TestConfiguredDefaults();
    await TestQwenAsync("2", "qwen3.6-35b-a3b", "Qwen3.6Response.json", null);
    await TestQwenAsync("2", "qwen3.6-35b-a3b", "Qwen3.6Response.json", 20);
    await TestQwenAsync("3", "qwen4-35b-a3b", "Qwen4Response.json", null);
    await TestQwenAsync("3", "qwen4-35b-a3b", "Qwen4Response.json", 20);
    await TestQwenAsync("4", "glm-5.4", "Glm5.4Response.json", null, jpeg: true);
    await TestQwenAsync("4", "glm-5.4", "Glm5.4Response.json", 20);
    foreach (var effort in new[] { "low", "medium", "high" })
    {
        await TestQwenAsync("2", "qwen3.6-35b-a3b", "Qwen3.6Response.json", null, reasoningEffort: effort);
        await TestQwenAsync("3", "qwen4-35b-a3b", "Qwen4Response.json", null, reasoningEffort: effort);
        await TestQwenAsync("4", "glm-5.4", "Glm5.4Response.json", null, reasoningEffort: effort);
    }
    await TestPerModelSettingsAsync();
    await TestQwenErrorAsync("qwen4-35b-a3b", "Qwen4Response.json");
    await TestQwenErrorAsync("glm-5.4", "Glm5.4Response.json");
    await TestReasoningErrorAsync();
    await TestResponseCollisionsAsync();
    await TestResponseSecretAsync();
    await TestCancellationAsync();
    TestValidation();
    TestThinkingMode();
    await TestVisionAsync();
    await SberTests.RunAsync();
    await TestMenuAsync();
    Console.WriteLine("Passed: Sber OAuth, image upload and recognition, User Secrets, API errors, and menu; Yandex Qwen, GLM and Vision regression tests.");
    Console.WriteLine("Qwen4 and GLM image support was not tested against the real API.");
    Console.WriteLine("GigaChat-3-Pro image input support still requires live API verification.");
}
finally
{
    Environment.CurrentDirectory = originalDirectory;
    Directory.Delete(tempDirectory, recursive: true);
}

static void Assert(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

static async Task TestQwenAsync(string choice, string modelId, string responseFile, int? topK, bool jpeg = false,
    string? reasoningEffort = null, YandexChatSettings? settings = null)
{
    var response = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = $"recognized text from {modelId}" } } } });
    var handler = new MockHandler(HttpStatusCode.OK, response);
    using var client = new HttpClient(handler);
    var image = jpeg
        ? new byte[] { 0xff, 0xd8, 0xff, 1 }
        : new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1 };
    var imagePath = jpeg ? "test.jpg" : "test.png";
    await File.WriteAllBytesAsync(imagePath, image);
    var selectedModel = QwenModelSelection.FromChoice(choice);
    Assert(selectedModel.ModelId == modelId, "Menu selected the wrong model.");
    var temperature = settings?.Temperature ?? (modelId == "glm-5.4" ? 0.0 : 0.25);
    var topP = settings?.TopP ?? (modelId == "glm-5.4" ? 1.0 : 0.75);
    if (settings is not null)
    {
        topK = settings.TopK;
        reasoningEffort = settings.ReasoningEffort;
    }
    settings ??= new YandexChatSettings(temperature, topP, topK, reasoningEffort);
    var service = new YandexQwenOcrService(client, "folder", "test-key", selectedModel.ModelId, settings);

    Assert(await service.RecognizeAsync(imagePath) == $"recognized text from {modelId}", "Model response text changed.");
    Assert(await File.ReadAllTextAsync(responseFile) == response, "Qwen response was not saved.");
    if (modelId == "qwen4-35b-a3b")
        Assert((await File.ReadAllTextAsync("Qwen3.6Response.json")).Contains("qwen3.6-35b-a3b"),
            "Qwen4 overwrote the Qwen3.6 response.");
    if (modelId == "glm-5.4")
        Assert((await File.ReadAllTextAsync("Qwen3.6Response.json")).Contains("qwen3.6-35b-a3b")
            && (await File.ReadAllTextAsync("Qwen4Response.json")).Contains("qwen4-35b-a3b"),
            "GLM overwrote a Qwen response.");
    Assert(handler.Count == 1 && handler.Method == HttpMethod.Post, "Expected one Qwen POST.");
    Assert(handler.Uri == "https://ai.api.cloud.yandex.net/v1/chat/completions", "Qwen endpoint changed.");
    Assert(handler.Authorization == "Api-Key test-key" && handler.FolderId == "folder", "Qwen authentication changed.");

    using var json = JsonDocument.Parse(handler.Body!);
    var root = json.RootElement;
    Assert(root.GetProperty("model").GetString() == $"gpt://folder/{modelId}", "Incorrect Qwen model URI.");
    Assert(root.GetProperty("temperature").GetDouble() == temperature, "Incorrect temperature.");
    Assert(root.GetProperty("top_p").GetDouble() == topP, "Incorrect top_p.");
    Assert(root.TryGetProperty("top_k", out var value) == topK.HasValue, "Incorrect top_k presence.");
    if (topK.HasValue)
        Assert(value.GetInt32() == topK, "Incorrect top_k value.");
    Assert(root.TryGetProperty("reasoning_effort", out var effort) == (reasoningEffort is not null), "Incorrect reasoning_effort presence.");
    if (reasoningEffort is not null)
        Assert(effort.GetString() == reasoningEffort, "Incorrect reasoning_effort value.");
    Assert(!root.TryGetProperty("thinking_mode", out _) && !root.TryGetProperty("thinking", out _),
        "Application thinking setting leaked into the API payload.");
    var message = root.GetProperty("messages")[0];
    Assert(message.GetProperty("role").GetString() == "user", "Qwen message role changed.");
    var content = message.GetProperty("content");
    const string prompt = """
        Распознай весь рукописный текст на изображении.

        Правила:
        1. Сохраняй оригинальное написание.
        2. Не исправляй орфографические ошибки.
        3. Не добавляй отсутствующие слова.
        4. Сохраняй переносы строк.
        5. Если слово невозможно прочитать, используй [неразборчиво].
        6. Возвращай только распознанный текст.
        """;
    Assert(content[0].GetProperty("type").GetString() == "text"
        && content[0].GetProperty("text").GetString() == prompt, "Qwen prompt changed.");
    Assert(content[1].GetProperty("type").GetString() == "image_url"
        && content[1].GetProperty("image_url").GetProperty("url").GetString()
        == $"data:image/{(jpeg ? "jpeg" : "png")};base64,{Convert.ToBase64String(image)}", "Image encoding changed.");
}

static void TestConfiguredDefaults()
{
    using var config = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json")));
    foreach (var model in new[] { "qwen3.6-35b-a3b", "qwen4-35b-a3b", "glm-5.4" })
        Assert(YandexChatSettings.Load(config.RootElement, model) == new YandexChatSettings(0, 1, ReasoningEffort: "low"),
            $"Default Yandex settings changed for {model}.");
    foreach (var model in new[] { "GigaChat-2-Pro", "GigaChat-2-Max", "GigaChat-3-Ultra", "GigaChat-3-Pro" })
        Assert(SberChatSettings.Load(config.RootElement, model) == new SberChatSettings(0.1),
            $"Default Sber settings changed for {model}.");
}

static async Task TestPerModelSettingsAsync()
{
    using var config = JsonDocument.Parse("""
        {"YandexModels":{
          "qwen3.6-35b-a3b":{"Temperature":0.1,"TopP":0.4,"TopK":null,"ReasoningEffort":null},
          "qwen4-35b-a3b":{"Temperature":0.3,"TopP":0.6,"TopK":7,"ReasoningEffort":"medium"},
          "glm-5.4":{"Temperature":0.8,"TopP":0.9,"TopK":9,"ReasoningEffort":"high"}
        }}
        """);
    foreach (var (choice, model, output, temperature, topP, topK, reasoning) in new[]
    {
        ("2", "qwen3.6-35b-a3b", "Qwen3.6Response.json", 0.1, 0.4, (int?)null, (string?)null),
        ("3", "qwen4-35b-a3b", "Qwen4Response.json", 0.3, 0.6, (int?)7, "medium"),
        ("4", "glm-5.4", "Glm5.4Response.json", 0.8, 0.9, (int?)9, "high")
    })
    {
        var settings = YandexChatSettings.Load(config.RootElement, model);
        Assert(settings.Temperature == temperature && settings.TopP == topP && settings.TopK == topK
            && settings.ReasoningEffort == reasoning, $"Wrong settings loaded for {model}.");
        await TestQwenAsync(choice, model, output, null, settings: settings);
    }

    foreach (var json in new[] { "{}", """{"YandexModels":{}}""", """{"YandexModels":{"glm-5.4":null}}""" })
    {
        using var missing = JsonDocument.Parse(json);
        try
        {
            YandexChatSettings.Load(missing.RootElement, "glm-5.4");
            throw new Exception("Missing Yandex model settings were accepted.");
        }
        catch (InvalidOperationException ex)
        {
            Assert(ex.Message.Contains("YandexModels:glm-5.4"), "Missing Yandex model error lacks its path.");
        }
    }
}

static async Task TestQwenErrorAsync(string modelId, string responseFile)
{
    const string body = """{"error":{"message":"top_k unsupported"}}""";
    var handler = new MockHandler(HttpStatusCode.BadRequest, body);
    using var client = new HttpClient(handler);
    var service = new YandexQwenOcrService(client, "folder", "test-key", modelId, new YandexChatSettings(0, 1, 20));
    var otherResponse = await File.ReadAllTextAsync(modelId == "glm-5.4" ? "Qwen4Response.json" : "Glm5.4Response.json");
    try
    {
        await service.RecognizeAsync("test.png");
        throw new Exception("Expected API failure.");
    }
    catch (HttpRequestException ex)
    {
        Assert(ex.StatusCode == HttpStatusCode.BadRequest && ex.Message.Contains("HTTP 400")
            && ex.Message.Contains("top_k unsupported"), "API error details missing.");
        if (modelId == "glm-5.4")
            Assert(ex.Message.Contains("GLM"), "GLM error identifies the wrong model.");
    }
    Assert(handler.Count == 1, "The model retried an API failure.");
    Assert(await File.ReadAllTextAsync(responseFile) == body, "Error response was not saved.");
    Assert(await File.ReadAllTextAsync(modelId == "glm-5.4" ? "Qwen4Response.json" : "Glm5.4Response.json") == otherResponse,
        "Error response overwrote another model's response.");
    Assert((await File.ReadAllTextAsync("Qwen3.6Response.json")).Contains("qwen3.6-35b-a3b"),
        "Qwen4 error overwrote the Qwen3.6 response.");
}

static async Task TestReasoningErrorAsync()
{
    const string body = """{"error":{"message":"reasoning_effort unsupported"}}""";
    var handler = new MockHandler(HttpStatusCode.BadRequest, body);
    using var client = new HttpClient(handler);
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", new YandexChatSettings(0, 1, ReasoningEffort: "high"));
    try
    {
        await service.RecognizeAsync("test.png");
        throw new Exception("Expected API failure.");
    }
    catch (HttpRequestException ex)
    {
        Assert(ex.StatusCode == HttpStatusCode.BadRequest && ex.Message.Contains("reasoning_effort unsupported"),
            "Reasoning API error details missing.");
    }
    Assert(handler.Count == 1, "The model retried without the configured reasoning effort.");
    Assert(await File.ReadAllTextAsync("Qwen4Response.json") == body, "Reasoning error response was not saved.");
}

static async Task TestResponseCollisionsAsync()
{
    using var client = new HttpClient(new MockHandler(HttpStatusCode.OK, "{}"));
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", new YandexChatSettings(0, 1));
    foreach (var name in new[] { "qwen3.6response.png", "QWEN4RESPONSE.png", "gLm5.4response.png" })
    {
        await File.WriteAllBytesAsync(name, new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a });
        try
        {
            YandexQwenOcrService.EnsureNoVisionResponseCollision(name);
            throw new Exception("Expected Vision filename collision.");
        }
        catch (InvalidOperationException ex)
        {
            Assert(ex.Message.Contains("collide"), "Unexpected collision error.");
        }
        try
        {
            await service.RecognizeAsync(name);
            throw new Exception("Expected Qwen filename collision.");
        }
        catch (InvalidOperationException ex)
        {
            Assert(ex.Message.Contains("collide"), "Unexpected collision error.");
        }
    }
}

static async Task TestResponseSecretAsync()
{
    var handler = new MockHandler(HttpStatusCode.BadRequest, """{"error":"test-key"}""");
    using var client = new HttpClient(handler);
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", new YandexChatSettings(0, 1));
    var previousResponse = await File.ReadAllTextAsync("Qwen4Response.json");
    try
    {
        await service.RecognizeAsync("test.png");
        throw new Exception("Expected secret-bearing response to be rejected.");
    }
    catch (InvalidOperationException ex)
    {
        Assert(!ex.Message.Contains("test-key") && ex.Message.Contains("not saved"), "Secret protection failed.");
    }
    Assert(await File.ReadAllTextAsync("Qwen4Response.json") == previousResponse, "Secret-bearing response was saved.");
}

static async Task TestCancellationAsync()
{
    var handler = new MockHandler(HttpStatusCode.OK, "{}");
    using var client = new HttpClient(handler);
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", new YandexChatSettings(0, 1));
    try
    {
        await service.RecognizeAsync("test.png", cancellation.Token);
        throw new Exception("Expected cancellation.");
    }
    catch (OperationCanceledException)
    {
        Assert(handler.Count == 0, "A canceled request was sent.");
    }
}

static void TestValidation()
{
    using var client = new HttpClient(new MockHandler(HttpStatusCode.OK, "{}"));
    foreach (var value in new[] { -0.01, 1.01, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", new YandexChatSettings(value, 1)), "temperature");
    foreach (var value in new[] { -0.01, 1.01, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", "qwen3.6-35b-a3b", new YandexChatSettings(0, value)), "topP");
    foreach (var value in new[] { 0, -1, int.MinValue })
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", "qwen3.6-35b-a3b", new YandexChatSettings(0, 1, value)), "topK");
    foreach (var value in new[] { "", "none", "Low", " high ", "1" })
    {
        try
        {
            _ = new YandexQwenOcrService(client, "folder", "test-key", "qwen3.6-35b-a3b", new YandexChatSettings(0, 1, ReasoningEffort: value));
            throw new Exception($"Expected reasoning effort validation failure: {value}");
        }
        catch (ArgumentException ex)
        {
            Assert(ex.ParamName == "reasoningEffort", "Unexpected invalid parameter.");
        }
    }
    _ = new YandexQwenOcrService(client, "folder", "test-key", "qwen3.6-35b-a3b", new YandexChatSettings(0, 0, 1));
    _ = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", new YandexChatSettings(1, 1, int.MaxValue));
    try
    {
        _ = new YandexQwenOcrService(client, "folder", "test-key", "unsupported", new YandexChatSettings(0, 1));
        throw new Exception("Expected unsupported model rejection.");
    }
    catch (ArgumentException ex)
    {
        Assert(ex.ParamName == "modelId", "Unexpected invalid parameter.");
    }
}

static void ExpectOutOfRange(Action action, string parameter)
{
    try
    {
        action();
        throw new Exception($"Expected {parameter} validation failure.");
    }
    catch (ArgumentOutOfRangeException ex)
    {
        Assert(ex.ParamName == parameter, $"Unexpected invalid parameter: {ex.ParamName}");
    }
}

static void TestThinkingMode()
{
    var handler = new MockHandler(HttpStatusCode.OK, "{}");
    using var client = new HttpClient(handler);
    foreach (var model in new[] { "qwen3.6-35b-a3b", "qwen4-35b-a3b", "glm-5.4" })
    {
        foreach (var thinking in new[] { true, false })
        {
            try
            {
                _ = new YandexQwenOcrService(client, "folder", "test-key", model, new YandexChatSettings(0, 1, ThinkingMode: thinking));
                throw new Exception($"Expected explicit thinking to be rejected for {model}.");
            }
            catch (ArgumentException ex)
            {
                Assert(ex.Message.Contains($"YandexModels:{model}:ThinkingMode")
                    && ex.Message.Contains("not verified"), "Missing model-specific thinking configuration error.");
            }
            foreach (var effort in new[] { "low", "medium", "high" })
            {
                try
                {
                    _ = new YandexQwenOcrService(client, "folder", "test-key", model,
                        new YandexChatSettings(0, 1, ReasoningEffort: effort, ThinkingMode: thinking));
                    throw new Exception("Expected conflicting reasoning configuration to be rejected.");
                }
                catch (ArgumentException ex)
                {
                    Assert(ex.Message.Contains($"YandexModels:{model}:ThinkingMode") && ex.Message.Contains($"YandexModels:{model}:ReasoningEffort")
                        && ex.Message.Contains("cannot both be set"), "Missing reasoning conflict error.");
                }
            }
        }
    }
    Assert(handler.Count == 0, "Invalid thinking configuration sent a request.");
}

static async Task TestVisionAsync()
{
    const string response = """{"result":{"textAnnotation":{"fullText":"vision text"}}}""";
    var handler = new MockHandler(HttpStatusCode.OK, response);
    using var client = new HttpClient(handler);
    var service = new YandexHandwrittenOcrService(client, "folder", "test-key");
    Assert(await service.RecognizeAsync("test.png") == "vision text", "Vision response changed.");
    Assert(await File.ReadAllTextAsync("test.json") == response, "Vision response was not saved.");
    Assert(handler.Count == 1 && handler.Uri == "https://ai.api.cloud.yandex.net/ocr/v1/recognizeText"
        && handler.Authorization == "Api-Key test-key" && handler.FolderId == "folder", "Vision request changed.");
    using var json = JsonDocument.Parse(handler.Body!);
    var root = json.RootElement;
    Assert(root.GetProperty("model").GetString() == "handwritten"
        && root.GetProperty("mimeType").GetString() == "PNG"
        && root.GetProperty("content").GetString() == Convert.ToBase64String(await File.ReadAllBytesAsync("test.png"))
        && root.GetProperty("languageCodes")[0].GetString() == "ru"
        && root.GetProperty("languageCodes")[1].GetString() == "en"
        && !root.TryGetProperty("top_p", out _) && !root.TryGetProperty("top_k", out _)
        && !root.TryGetProperty("reasoning_effort", out _), "Vision payload changed.");
}

static async Task TestMenuAsync()
{
    var source = Path.GetDirectoryName(typeof(YandexQwenOcrService).Assembly.Location)!;
    var appDirectory = Path.Combine(Environment.CurrentDirectory, "app");
    Directory.CreateDirectory(appDirectory);
    foreach (var file in Directory.GetFiles(source, "*.dll"))
        File.Copy(file, Path.Combine(appDirectory, Path.GetFileName(file)), overwrite: true);
    foreach (var name in new[] { "YandexOcr.deps.json", "YandexOcr.runtimeconfig.json" })
        File.Copy(Path.Combine(source, name), Path.Combine(appDirectory, name), overwrite: true);
    await File.WriteAllTextAsync(Path.Combine(appDirectory, "Qwen4Response.png"), "not an image");
    await File.WriteAllTextAsync(Path.Combine(appDirectory, "image with spaces.png"), "not an image");

    async Task<(string Output, string Error)> RunAsync(string qwen, string input, int expectedExitCode = 1, bool useSecrets = false,
        string? yandexModels = null, string? sberModels = null)
    {
        yandexModels ??= $$"""{"qwen3.6-35b-a3b":{{qwen}},"qwen4-35b-a3b":{{qwen}},"glm-5.4":{{qwen}}}""";
        sberModels ??= """{"GigaChat-2-Pro":{"Temperature":0.1},"GigaChat-2-Max":{"Temperature":0.1},"GigaChat-3-Ultra":{"Temperature":0.1},"GigaChat-3-Pro":{"Temperature":0.1}}""";
        await File.WriteAllTextAsync(Path.Combine(appDirectory, "appsettings.json"),
            $$"""{"YandexOcr":{"ApiKey":""},"YandexModels":{{yandexModels}},"SberModels":{{sberModels}}}""");
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = appDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(appDirectory, "YandexOcr.dll"));
        start.Environment["APPDATA"] = appDirectory;
        if (useSecrets)
            start.Environment.Remove("YANDEX_OCR_API_KEY");
        else
            start.Environment["YANDEX_OCR_API_KEY"] = "test-key";
        using var process = Process.Start(start) ?? throw new Exception("Failed to start application.");
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert(process.ExitCode == expectedExitCode, $"Unexpected process exit code: {process.ExitCode}");
        return (await output, await error);
    }

    var result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""",
        "invalid\n1\nQwen4Response.png\n2\nQwen4Response.png\n3\nQwen4Response.png\n3\nQwen4Response.png\n4\nQwen4Response.png\n0\n");
    Assert(result.Output.Contains("Invalid choice.") && result.Output.Contains("YANDEX VISION OCR HANDWRITTEN")
        && result.Output.Contains("QWEN3.6-35B-A3B")
        && result.Output.Split("QWEN4-35B-A3B").Length == 3 && result.Output.Contains("Temperature: 0.0")
        && result.Output.Contains("TopP: 1.0") && result.Output.Contains("TopK: disabled")
        && result.Output.Contains("ReasoningEffort: not set (API default)")
        && result.Output.Contains($"4. GLM 5.4{Environment.NewLine}")
        && result.Output.Contains($"================================{Environment.NewLine}GLM 5.4{Environment.NewLine}================================")
        && result.Output.Contains("Recognizing handwritten text...")
        && result.Error.Split("collide").Length == 6, "Model selection or display changed.");
    result = await RunAsync("""{"Temperature":0.0,"TopP":0.5,"TopK":20}""", "2\nQwen4Response.png\n0\n");
    Assert(result.Output.Contains("TopK: 20 (experimental)"), "Experimental TopK is not displayed.");
    result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", "4\nQwen4Response.png\n0\n");
    var newline = Environment.NewLine;
    Assert(result.Output.Contains($"================================{newline}GLM 5.4{newline}================================{newline}{newline}"
        + $"Image file path: Temperature: 0.0{newline}TopP: 1.0{newline}TopK: disabled{newline}ReasoningEffort: not set (API default){newline}ThinkingMode: not set (API default){newline}{newline}Recognizing handwritten text...")
        && result.Output.Split("HANDWRITTEN TEXT RECOGNITION").Length == 3
        && result.Error.Contains("collide"), "GLM display or return to menu changed.");
    result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", "0\n", 0);
    Assert(!result.Output.Contains("YANDEX VISION OCR HANDWRITTEN") && result.Error.Length == 0,
        "Exit triggered a recognition attempt.");
    result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", "8\n0\n", useSecrets: true);
    Assert(result.Output.Contains("8. List available Sber models") && result.Output.Contains("AVAILABLE SBER MODELS")
        && result.Output.Split("HANDWRITTEN TEXT RECOGNITION").Length == 3
        && result.Error.Contains("Set Sber:AuthorizationKey and Sber:Scope")
        && !result.Output.Contains("Image file path:"), "Model listing menu selection failed.");
    foreach (var (choice, model) in new[]
    {
        ("1", "YANDEX VISION OCR HANDWRITTEN"), ("2", "QWEN3.6-35B-A3B"),
        ("3", "QWEN4-35B-A3B"), ("4", "GLM 5.4"), ("5", "SBER GIGACHAT-2-PRO"),
        ("6", "SBER GIGACHAT-2-MAX"), ("7", "SBER GIGACHAT-3-ULTRA"), ("9", "SBER GIGACHAT-3-PRO")
    })
    {
        foreach (var empty in new[] { "", "   ", "\"  \"" })
        {
            result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", $"{choice}\n{empty}\n0\n");
            Assert(result.Output.Contains(model) && result.Output.Contains("Image file path:")
                && result.Error.Contains("image file path is required")
                && result.Output.Split("HANDWRITTEN TEXT RECOGNITION").Length == 3,
                $"Empty path or return to menu failed for {model}.");
        }
        result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", $"{choice}\nmissing.png\n0\n");
        Assert(result.Error.Contains($"Image file not found: {Path.Combine(appDirectory, "missing.png")}")
            && result.Output.Split("HANDWRITTEN TEXT RECOGNITION").Length == 3, $"Missing path failed for {model}.");
        result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", $"{choice}\nbad\0path\n0\n");
        Assert(result.Error.Contains("Error:") && !result.Error.Contains("Image file not found:")
            && result.Output.Split("HANDWRITTEN TEXT RECOGNITION").Length == 3, $"Invalid path failed for {model}.");
        foreach (var path in new[]
        {
            "image with spaces.png", "\"image with spaces.png\"",
            Path.Combine(appDirectory, "image with spaces.png"), $"\"{Path.Combine(appDirectory, "image with spaces.png")}\""
        })
        {
            result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", $"{choice}\n{path}\n0\n");
            Assert(result.Output.Contains("Image file path:")
                && result.Error.Contains(choice is "1" or "2" or "3" or "4" ? "Unsupported image format" : "Set Sber:AuthorizationKey")
                && result.Output.Split("HANDWRITTEN TEXT RECOGNITION").Length == 3,
                $"Valid path was not passed to {model}: {path}");
        }
    }
    var secretDirectory = Path.Combine(appDirectory, "Microsoft", "UserSecrets", "YandexOcr-914390b3-9bc5-4cee-8bc0-756f769dc497");
    Directory.CreateDirectory(secretDirectory);
    await File.WriteAllTextAsync(Path.Combine(secretDirectory, "secrets.json"),
        """{"Sber:AuthorizationKey":"test-key","Sber:Scope":"GIGACHAT_API_PERS"}""");
    foreach (var choice in new[] { "5", "6", "7", "9" })
    {
        result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", $"{choice}\nimage with spaces.png\n0\n", useSecrets: true);
        Assert(result.Error.Contains("Unsupported image format") && !result.Error.Contains("Set Sber:"),
            "Sber User Secrets were not loaded independently of Yandex.");
    }
    foreach (var (choice, model) in new[]
    {
        ("5", "GigaChat-2-Pro"), ("6", "GigaChat-2-Max"), ("7", "GigaChat-3-Ultra"), ("9", "GigaChat-3-Pro")
    })
    {
        result = await RunAsync("{}", $"{choice}\nimage with spaces.png\n0\n", useSecrets: true,
            sberModels: $$$"""{"{{{model}}}":{"Temperature":0.4}}""");
        Assert(result.Error.Contains("Unsupported image format"), $"Selected Sber settings were not loaded for {model}.");
        result = await RunAsync("{}", $"{choice}\nimage with spaces.png\n0\n", useSecrets: true, sberModels: "{}");
        Assert(result.Error.Contains($"SberModels:{model}") && !result.Error.Contains("Unsupported image format"),
            $"Missing Sber settings were not rejected for {model}.");
        result = await RunAsync("{}", $"{choice}\nimage with spaces.png\n0\n", useSecrets: true,
            sberModels: $$$"""{"{{{model}}}":{"Temperature":0}}""");
        Assert(result.Error.Contains($"SberModels:{model}:Temperature") && !result.Error.Contains("Unsupported image format"),
            $"Invalid Sber settings were not rejected for {model}.");
    }
    await File.WriteAllTextAsync(Path.Combine(secretDirectory, "secrets.json"), """{"YandexOcr:ApiKey":"test-key"}""");
    result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", "1\nQwen4Response.png\n0\n", useSecrets: true);
    Assert(result.Error.Contains("collide"), "Yandex User Secrets were not loaded.");

    foreach (var (choice, model, temperature) in new[]
    {
        ("2", "qwen3.6-35b-a3b", "0.1"), ("3", "qwen4-35b-a3b", "0.3"), ("4", "glm-5.4", "0.8")
    })
    {
        result = await RunAsync("{}", $"{choice}\nQwen4Response.png\n0\n",
            yandexModels: $$$"""{"{{{model}}}":{"Temperature":{{{temperature}}},"TopP":1,"TopK":null}}""");
        Assert(result.Output.Contains($"Temperature: {temperature}") && result.Error.Contains("collide"),
            $"Selected Yandex settings were not loaded for {model}.");
        result = await RunAsync("{}", $"{choice}\nQwen4Response.png\n0\n", yandexModels: "{}");
        Assert(result.Error.Contains($"YandexModels:{model}") && !result.Error.Contains("collide"),
            $"Missing Yandex settings were not rejected for {model}.");
    }
    foreach (var value in new[] { "-0.1", "1.1", "1e999", "\"0.5\"", "null" })
    {
        result = await RunAsync($$"""{"Temperature":{{value}},"TopP":1,"TopK":null}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:Temperature"), $"Invalid Temperature accepted: {value}");
    }
    foreach (var value in new[] { "-0.1", "1.1", "1e999", "\"0.5\"", "null" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":{{value}},"TopK":null}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:TopP"), $"Invalid TopP accepted: {value}");
    }
    foreach (var value in new[] { "0", "-1", "1.5", "\"20\"", "2147483648", "true" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":1,"TopK":{{value}}}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:TopK"), $"Invalid TopK accepted: {value}");
    }
    result = await RunAsync("""{"Temperature":0,"TopK":null}""", "2\nQwen4Response.png\n0\n");
    Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:TopP"), "Missing TopP accepted.");
    result = await RunAsync("""{"Temperature":0,"TopP":1}""", "2\nQwen4Response.png\n0\n");
    Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:TopK"), "Missing TopK accepted.");
    foreach (var effort in new[] { "low", "medium", "high" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":1,"TopK":null,"ReasoningEffort":"{{effort}}"}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Output.Contains($"ReasoningEffort: {effort}") && result.Error.Contains("collide"),
            $"ReasoningEffort was not displayed: {effort}");
    }
    result = await RunAsync("""{"Temperature":0,"TopP":1,"TopK":null,"ReasoningEffort":null}""", "2\nQwen4Response.png\n0\n");
    Assert(result.Output.Contains("ReasoningEffort: not set (API default)") && result.Error.Contains("collide"),
        "Null ReasoningEffort was not displayed.");
    foreach (var value in new[] { "\"\"", "\"none\"", "\"LOW\"", "\" low \"", "0", "true", "[]", "{}" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":1,"TopK":null,"ReasoningEffort":{{value}}}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:ReasoningEffort") && !result.Error.Contains("collide"),
            $"Invalid ReasoningEffort accepted: {value}");
    }
    result = await RunAsync("""{"Temperature":0,"TopP":1,"TopK":null,"ReasoningEffort":true}""", "1\nQwen4Response.png\n0\n");
    Assert(result.Error.Contains("collide") && !result.Error.Contains("ReasoningEffort"),
        "ReasoningEffort affected Vision.");
    result = await RunAsync("""{"Temperature":0,"TopP":1,"TopK":null,"ThinkingMode":null}""", "2\nQwen4Response.png\n0\n");
    Assert(result.Output.Contains("ThinkingMode: not set (API default)") && result.Error.Contains("collide"),
        "Null ThinkingMode was not accepted.");
    foreach (var value in new[] { "\"true\"", "0", "[]", "{}" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":1,"TopK":null,"ThinkingMode":{{value}}}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:ThinkingMode must be null, true, or false")
            && !result.Error.Contains("collide"), $"Invalid ThinkingMode accepted: {value}");
    }
    foreach (var value in new[] { "true", "false" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":1,"TopK":null,"ThinkingMode":{{value}}}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Error.Contains("YandexModels:qwen3.6-35b-a3b:ThinkingMode") && result.Error.Contains("not verified")
            && !result.Error.Contains("collide"), $"Explicit ThinkingMode accepted: {value}");
        result = await RunAsync($$"""{"Temperature":0,"TopP":1,"TopK":null,"ThinkingMode":{{value}},"ReasoningEffort":"low"}""", "2\nQwen4Response.png\n0\n");
        Assert(result.Error.Contains("cannot both be set") && !result.Error.Contains("collide"),
            $"Conflicting settings accepted: {value}");
    }
    result = await RunAsync("""{"Temperature":0,"TopP":1,"TopK":null,"ThinkingMode":true}""", "1\nQwen4Response.png\n0\n");
    Assert(result.Error.Contains("collide") && !result.Error.Contains("ThinkingMode"),
        "ThinkingMode affected Vision.");
}

sealed class MockHandler(HttpStatusCode status, string response) : HttpMessageHandler
{
    public int Count { get; private set; }
    public HttpMethod? Method { get; private set; }
    public string? Uri { get; private set; }
    public string? Authorization { get; private set; }
    public string? FolderId { get; private set; }
    public string? Body { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Count++;
        Method = request.Method;
        Uri = request.RequestUri?.ToString();
        Authorization = request.Headers.Authorization?.ToString();
        FolderId = request.Headers.GetValues("x-folder-id").Single();
        Body = await request.Content!.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(status) { Content = new StringContent(response) };
    }
}
