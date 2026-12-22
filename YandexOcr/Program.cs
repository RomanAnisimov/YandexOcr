using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;

try
{
    var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    using var config = JsonDocument.Parse(await File.ReadAllTextAsync(configPath));
    var settings = config.RootElement.GetProperty("YandexOcr");
    var folderId = "b1gst25uegdluvmgg6kr";
    var imagePath = "lot-13-belyj-min.jpg";
    var apiKey = "AQVN34arYu6Au41zJEcD1sixxB_snEb3wNOQ6lhk";
    if (string.IsNullOrWhiteSpace(apiKey))
        apiKey = settings.GetProperty("ApiKey").GetString();

    if (string.IsNullOrWhiteSpace(apiKey))
        throw new InvalidOperationException("Set YANDEX_OCR_API_KEY or YandexOcr:ApiKey in appsettings.json.");
    if (string.IsNullOrWhiteSpace(folderId))
        throw new InvalidOperationException("YandexOcr:FolderId is missing in appsettings.json.");
    if (string.IsNullOrWhiteSpace(imagePath))
        throw new InvalidOperationException("YandexOcr:ImagePath is missing in appsettings.json.");

    using var httpClient = new HttpClient();
    var visionService = new YandexHandwrittenOcrService(httpClient, folderId, apiKey);
    var qwenService = new YandexQwenOcrService(httpClient, folderId, apiKey);

    await RunRecognitionAsync("YANDEX VISION OCR HANDWRITTEN",
        () => visionService.RecognizeAsync(imagePath), apiKey);
    await RunRecognitionAsync("QWEN3.6-35B-A3B",
        () => qwenService.RecognizeAsync(imagePath), apiKey);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                           or InvalidOperationException or HttpRequestException or TaskCanceledException
                           or KeyNotFoundException or ArgumentException)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    Environment.ExitCode = 1;
}

static async Task RunRecognitionAsync(string name, Func<Task<string>> recognize, string apiKey)
{
    Console.WriteLine("================================");
    Console.WriteLine(name);
    Console.WriteLine("================================");
    Console.WriteLine();

    try
    {
        var text = await recognize();
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException("The model returned no recognized text.");
        Console.WriteLine(text);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                               or InvalidOperationException or HttpRequestException or TaskCanceledException
                               or KeyNotFoundException or ArgumentException)
    {
        Console.Error.WriteLine($"Error: {ex.Message.Replace(apiKey, "[redacted]", StringComparison.Ordinal)}");
        Environment.ExitCode = 1;
    }

    Console.WriteLine();
}
