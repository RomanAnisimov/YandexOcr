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
    await TestQwenAsync(null);
    await TestQwenAsync(20);
    await TestQwenErrorAsync();
    TestValidation();
    await TestVisionAsync();
    await TestMenuAsync();
    Console.WriteLine("All mocked HTTP and menu tests passed.");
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

static async Task TestQwenAsync(int? topK)
{
    const string response = """{"choices":[{"message":{"content":"recognized text"}}]}""";
    var handler = new MockHandler(HttpStatusCode.OK, response);
    using var client = new HttpClient(handler);
    var image = new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1 };
    await File.WriteAllBytesAsync("test.png", image);
    var service = new YandexQwenOcrService(client, "folder", "test-key", 0.25, 0.75, topK);

    Assert(await service.RecognizeAsync("test.png") == "recognized text", "Qwen response text changed.");
    Assert(await File.ReadAllTextAsync("QwenResponse.json") == response, "Qwen response was not saved.");
    Assert(handler.Count == 1 && handler.Method == HttpMethod.Post, "Expected one Qwen POST.");
    Assert(handler.Uri == "https://ai.api.cloud.yandex.net/v1/chat/completions", "Qwen endpoint changed.");
    Assert(handler.Authorization == "Api-Key test-key" && handler.FolderId == "folder", "Qwen authentication changed.");

    using var json = JsonDocument.Parse(handler.Body!);
    var root = json.RootElement;
    Assert(root.GetProperty("model").GetString() == "gpt://folder/qwen3.6-35b-a3b", "Qwen model changed.");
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
    var service = new YandexQwenOcrService(client, "folder", "test-key", 0, 1, 20);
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
    Assert(await File.ReadAllTextAsync("QwenResponse.json") == body, "Qwen error response was not saved.");
}

static void TestValidation()
{
    using var client = new HttpClient(new MockHandler(HttpStatusCode.OK, "{}"));
    foreach (var value in new[] { -0.01, 1.01, double.NaN, double.NegativeInfinity, double.PositiveInfinity })
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", 0, value), "topP");
    foreach (var value in new[] { 0, -1, int.MinValue })
        ExpectOutOfRange(() => new YandexQwenOcrService(client, "folder", "test-key", 0, 1, value), "topK");
    _ = new YandexQwenOcrService(client, "folder", "test-key", 0, 0, 1);
    _ = new YandexQwenOcrService(client, "folder", "test-key", 1, 1, int.MaxValue);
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

    async Task<(string Output, string Error)> RunAsync(string qwen, string input)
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
        Assert(process.ExitCode == 1, "Expected missing-image or configuration error.");
        return (await output, await error);
    }

    var result = await RunAsync("""{"Temperature":0.0,"TopP":1.0,"TopK":null}""", "invalid\n1\n2\n0\n");
    Assert(result.Output.Contains("Invalid choice.") && result.Output.Contains("YANDEX VISION OCR HANDWRITTEN")
        && result.Output.Contains("QWEN3.6-35B-A3B") && result.Output.Contains("Temperature: 0.0")
        && result.Output.Contains("TopP: 1.0") && result.Output.Contains("TopK: disabled")
        && result.Error.Split("Image file not found:").Length == 3, "Model selection or display changed.");
    result = await RunAsync("""{"Temperature":0.0,"TopP":0.5,"TopK":20}""", "2\n0\n");
    Assert(result.Output.Contains("TopK: 20 (experimental)"), "Experimental TopK is not displayed.");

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
