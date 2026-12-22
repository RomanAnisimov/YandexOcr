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
    await TestQwenAsync("2", "qwen3.6-35b-a3b", "Qwen3.6Response.json", null);
    await TestQwenAsync("2", "qwen3.6-35b-a3b", "Qwen3.6Response.json", 20);
    await TestQwenAsync("3", "qwen4-35b-a3b", "Qwen4Response.json", null);
    await TestQwenAsync("3", "qwen4-35b-a3b", "Qwen4Response.json", 20);
    await TestQwenErrorAsync();
    await TestResponseCollisionsAsync();
    await TestResponseSecretAsync();
    await TestCancellationAsync();
    TestValidation();
    await TestVisionAsync();
    await TestMenuAsync();
    Console.WriteLine("Passed: Qwen3.6 and Qwen4 mocked requests (TopK enabled and disabled), API errors, response collisions, secret protection, cancellation, validation, Vision, and interactive menu.");
    Console.WriteLine("Qwen4 image support was not tested against the real API.");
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

static async Task TestQwenAsync(string choice, string modelId, string responseFile, int? topK)
{
    var response = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = $"recognized text from {modelId}" } } } });
    var handler = new MockHandler(HttpStatusCode.OK, response);
    using var client = new HttpClient(handler);
    var image = new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1 };
    await File.WriteAllBytesAsync("test.png", image);
    var selectedModel = QwenModelSelection.FromChoice(choice);
    Assert(selectedModel.ModelId == modelId, "Menu selected the wrong Qwen model.");
    var service = new YandexQwenOcrService(client, "folder", "test-key", selectedModel.ModelId, 0.25, 0.75, topK);

    Assert(await service.RecognizeAsync("test.png") == $"recognized text from {modelId}", "Qwen response text changed.");
    Assert(await File.ReadAllTextAsync(responseFile) == response, "Qwen response was not saved.");
    if (modelId == "qwen4-35b-a3b")
        Assert((await File.ReadAllTextAsync("Qwen3.6Response.json")).Contains("qwen3.6-35b-a3b"),
            "Qwen4 overwrote the Qwen3.6 response.");
    Assert(handler.Count == 1 && handler.Method == HttpMethod.Post, "Expected one Qwen POST.");
    Assert(handler.Uri == "https://ai.api.cloud.yandex.net/v1/chat/completions", "Qwen endpoint changed.");
    Assert(handler.Authorization == "Api-Key test-key" && handler.FolderId == "folder", "Qwen authentication changed.");

    using var json = JsonDocument.Parse(handler.Body!);
    var root = json.RootElement;
    Assert(root.GetProperty("model").GetString() == $"gpt://folder/{modelId}", "Incorrect Qwen model URI.");
    Assert(root.GetProperty("temperature").GetDouble() == 0.25, "Incorrect temperature.");
    Assert(root.GetProperty("top_p").GetDouble() == 0.75, "Incorrect top_p.");
    Assert(root.TryGetProperty("top_k", out var value) == topK.HasValue, "Incorrect top_k presence.");
    if (topK.HasValue)
        Assert(value.GetInt32() == topK, "Incorrect top_k value.");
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
        == $"data:image/png;base64,{Convert.ToBase64String(image)}", "Qwen image encoding changed.");
}

static async Task TestQwenErrorAsync()
{
    const string body = """{"error":{"message":"top_k unsupported"}}""";
    var handler = new MockHandler(HttpStatusCode.BadRequest, body);
    using var client = new HttpClient(handler);
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", 0, 1, 20);
    try
    {
        await service.RecognizeAsync("test.png");
        throw new Exception("Expected API failure.");
    }
    catch (HttpRequestException ex)
    {
        Assert(ex.StatusCode == HttpStatusCode.BadRequest && ex.Message.Contains("HTTP 400")
            && ex.Message.Contains("top_k unsupported"), "API error details missing.");
    }
    Assert(handler.Count == 1, "Qwen retried an API failure.");
    Assert(await File.ReadAllTextAsync("Qwen4Response.json") == body, "Qwen error response was not saved.");
    Assert((await File.ReadAllTextAsync("Qwen3.6Response.json")).Contains("qwen3.6-35b-a3b"),
        "Qwen4 error overwrote the Qwen3.6 response.");
}

static async Task TestResponseCollisionsAsync()
{
    using var client = new HttpClient(new MockHandler(HttpStatusCode.OK, "{}"));
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", 0, 1);
    foreach (var name in new[] { "qwen3.6response.png", "QWEN4RESPONSE.png" })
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
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", 0, 1);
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
    var service = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", 0, 1);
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
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", value, 1), "temperature");
    foreach (var value in new[] { -0.01, 1.01, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", "qwen3.6-35b-a3b", 0, value), "topP");
    foreach (var value in new[] { 0, -1, int.MinValue })
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", "qwen3.6-35b-a3b", 0, 1, value), "topK");
    _ = new YandexQwenOcrService(client, "folder", "test-key", "qwen3.6-35b-a3b", 0, 0, 1);
    _ = new YandexQwenOcrService(client, "folder", "test-key", "qwen4-35b-a3b", 1, 1, int.MaxValue);
    try
    {
        _ = new YandexQwenOcrService(client, "folder", "test-key", "unsupported", 0, 1);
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
        && !root.TryGetProperty("top_p", out _) && !root.TryGetProperty("top_k", out _), "Vision payload changed.");
}

static async Task TestMenuAsync()
{
    var source = Path.GetDirectoryName(typeof(YandexQwenOcrService).Assembly.Location)!;
    var appDirectory = Path.Combine(Environment.CurrentDirectory, "app");
    Directory.CreateDirectory(appDirectory);
    foreach (var name in new[] { "YandexOcr.dll", "YandexOcr.deps.json", "YandexOcr.runtimeconfig.json" })
        File.Copy(Path.Combine(source, name), Path.Combine(appDirectory, name));

    async Task<(string Output, string Error)> RunAsync(string qwen, string input, int expectedExitCode = 1)
    {
        await File.WriteAllTextAsync(Path.Combine(appDirectory, "appsettings.json"),
            $$"""{"YandexOcr":{"ApiKey":""},"Qwen":{{qwen}}}""");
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
        using var process = Process.Start(start) ?? throw new Exception("Failed to start application.");
        await process.StandardInput.WriteAsync(input);
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert(process.ExitCode == expectedExitCode, $"Unexpected process exit code: {process.ExitCode}");
        return (await output, await error);
    }

    var result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", "invalid\n1\n2\n3\n3\n0\n");
    Assert(result.Output.Contains("Invalid choice.") && result.Output.Contains("YANDEX VISION OCR HANDWRITTEN")
        && result.Output.Contains("QWEN3.6-35B-A3B")
        && result.Output.Split("QWEN4-35B-A3B").Length == 3 && result.Output.Contains("Temperature: 0.0")
        && result.Output.Contains("TopP: 1.0") && result.Output.Contains("TopK: disabled")
        && result.Error.Split("Image file not found:").Length == 5, "Model selection or display changed.");
    result = await RunAsync("""{"Temperature":0.0,"TopP":0.5,"TopK":20}""", "2\n0\n");
    Assert(result.Output.Contains("TopK: 20 (experimental)"), "Experimental TopK is not displayed.");
    result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", "0\n", 0);
    Assert(!result.Output.Contains("YANDEX VISION OCR HANDWRITTEN") && result.Error.Length == 0,
        "Exit triggered a recognition attempt.");

    foreach (var value in new[] { "-0.1", "1.1", "1e999", "\"0.5\"", "null" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":{{value}},"TopK":null}""", "2\n0\n");
        Assert(result.Error.Contains("Qwen:TopP"), $"Invalid TopP accepted: {value}");
    }
    foreach (var value in new[] { "0", "-1", "1.5", "\"20\"", "2147483648", "true" })
    {
        result = await RunAsync($$"""{"Temperature":0,"TopP":1,"TopK":{{value}}}""", "2\n0\n");
        Assert(result.Error.Contains("Qwen:TopK"), $"Invalid TopK accepted: {value}");
    }
    result = await RunAsync("""{"Temperature":0,"TopK":null}""", "2\n0\n");
    Assert(result.Error.Contains("Qwen:TopP"), "Missing TopP accepted.");
    result = await RunAsync("""{"Temperature":0,"TopP":1}""", "2\n0\n");
    Assert(result.Error.Contains("Qwen:TopK"), "Missing TopK accepted.");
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
