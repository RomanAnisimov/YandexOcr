using System.Text;
using System.Text.Json;

Console.OutputEncoding = Encoding.UTF8;

var choice = ReadChoice();
if (choice is null)
    return;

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

    do
    {
        if (choice == "1")
            await RunRecognitionAsync("YANDEX VISION OCR HANDWRITTEN",
                () =>
                {
                    YandexQwenOcrService.EnsureNoVisionResponseCollision(imagePath);
                    return visionService.RecognizeAsync(imagePath);
                }, apiKey);
        else
        {
            var model = QwenModelSelection.FromChoice(choice);
            await RunRecognitionAsync(model.Name,
                () =>
                {
                    if (!config.RootElement.TryGetProperty("Qwen", out var qwen)
                        || qwen.ValueKind != JsonValueKind.Object
                        || !qwen.TryGetProperty("Temperature", out var temperatureSetting)
                        || temperatureSetting.ValueKind != JsonValueKind.Number
                        || !temperatureSetting.TryGetDouble(out var temperature))
                        throw new InvalidOperationException("Qwen:Temperature must be a number between 0.0 and 1.0, inclusive.");

                    if (!qwen.TryGetProperty("TopP", out var topPSetting)
                        || topPSetting.ValueKind != JsonValueKind.Number
                        || !topPSetting.TryGetDouble(out var topP))
                        throw new InvalidOperationException("Qwen:TopP must be a number between 0.0 and 1.0, inclusive.");

                    if (!qwen.TryGetProperty("TopK", out var topKSetting)
                        || (topKSetting.ValueKind != JsonValueKind.Null
                            && (topKSetting.ValueKind != JsonValueKind.Number
                                || !topKSetting.TryGetInt32(out _))))
                        throw new InvalidOperationException("Qwen:TopK must be null or a positive integer.");
                    int? topK = topKSetting.ValueKind == JsonValueKind.Null ? null : topKSetting.GetInt32();

                    bool? thinkingMode = null;
                    if (qwen.TryGetProperty("ThinkingMode", out var thinkingSetting))
                    {
                        thinkingMode = thinkingSetting.ValueKind switch
                        {
                            JsonValueKind.Null => null,
                            JsonValueKind.True => true,
                            JsonValueKind.False => false,
                            _ => throw new InvalidOperationException("Qwen:ThinkingMode must be null, true, or false.")
                        };
                    }

                    string? reasoningEffort = null;
                    if (qwen.TryGetProperty("ReasoningEffort", out var reasoningSetting))
                    {
                        if (reasoningSetting.ValueKind is not (JsonValueKind.Null or JsonValueKind.String))
                            throw new InvalidOperationException("Qwen:ReasoningEffort must be null, \"low\", \"medium\", or \"high\".");
                        reasoningEffort = reasoningSetting.GetString();
                    }

                    var qwenService = new YandexQwenOcrService(httpClient, folderId, apiKey, model.ModelId, temperature, topP, topK, reasoningEffort, thinkingMode);
                    Console.WriteLine($"Temperature: {temperatureSetting.GetRawText()}");
                    Console.WriteLine($"TopP: {topPSetting.GetRawText()}");
                    Console.WriteLine(topK is null ? "TopK: disabled" : $"TopK: {topK} (experimental)");
                    Console.WriteLine($"ReasoningEffort: {reasoningEffort ?? "not set (API default)"}");
                    Console.WriteLine($"ThinkingMode: {(thinkingMode is null ? "not set (API default)" : thinkingMode.Value ? "enabled" : "disabled")}");
                    Console.WriteLine();
                    Console.WriteLine("Recognizing handwritten text...");
                    Console.WriteLine();
                    return qwenService.RecognizeAsync(imagePath);
                }, apiKey);
        }

        choice = ReadChoice();
    }
    while (choice is not null);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                           or InvalidOperationException or HttpRequestException or TaskCanceledException
                           or KeyNotFoundException or ArgumentException)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    Environment.ExitCode = 1;
}

static string? ReadChoice()
{
    while (true)
    {
        Console.WriteLine("================================");
        Console.WriteLine("HANDWRITTEN TEXT RECOGNITION");
        Console.WriteLine("================================");
        Console.WriteLine();
        Console.WriteLine("Select recognition model:");
        Console.WriteLine();
        Console.WriteLine("1. Yandex Vision OCR Handwritten");
        Console.WriteLine("2. Qwen3.6-35B-A3B");
        Console.WriteLine("3. Qwen4-35B-A3B");
        Console.WriteLine("4. GLM 5.4");
        Console.WriteLine("0. Exit");
        Console.WriteLine();
        Console.Write("Enter your choice: ");

        var choice = Console.ReadLine()?.Trim();
        if (choice is null or "0")
            return null;
        if (choice is "1" or "2" or "3" or "4")
            return choice;

        Console.WriteLine("Invalid choice. Enter 0, 1, 2, 3, or 4.");
        Console.WriteLine();
    }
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

public static class QwenModelSelection
{
    public static (string Name, string ModelId) FromChoice(string choice) => choice switch
    {
        "2" => ("QWEN3.6-35B-A3B", "qwen3.6-35b-a3b"),
        "3" => ("QWEN4-35B-A3B", "qwen4-35b-a3b"),
        "4" => ("GLM 5.4", "glm-5.4"),
        _ => throw new ArgumentException("Unsupported multimodal menu choice.", nameof(choice))
    };
}
