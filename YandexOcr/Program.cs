using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

Console.OutputEncoding = Encoding.UTF8;

var choice = ReadChoice();
if (choice is null)
    return;

try
{
    var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    using var config = JsonDocument.Parse(await File.ReadAllTextAsync(configPath));
    var settings = config.RootElement.GetProperty("YandexOcr");
    var secrets = new ConfigurationBuilder().AddUserSecrets<SberGigaChatOcrService>().Build();
    var folderId = "b1gst25uegdluvmgg6kr";
    var apiKey = Environment.GetEnvironmentVariable("YANDEX_OCR_API_KEY")
        ?? secrets["YandexOcr:ApiKey"]
        ?? settings.GetProperty("ApiKey").GetString()
        ?? "";

    if (string.IsNullOrWhiteSpace(folderId))
        throw new InvalidOperationException("YandexOcr:FolderId is missing in appsettings.json.");
    using var httpClient = new HttpClient();

    do
    {
        if (choice == "8")
        {
            await RunRecognitionAsync("AVAILABLE SBER MODELS", async () =>
            {
                var authorizationKey = secrets["Sber:AuthorizationKey"];
                var scope = secrets["Sber:Scope"];
                if (string.IsNullOrWhiteSpace(authorizationKey) || string.IsNullOrWhiteSpace(scope))
                    throw new InvalidOperationException("Set Sber:AuthorizationKey and Sber:Scope in .NET User Secrets.");
                var service = new SberGigaChatOcrService(httpClient, authorizationKey, scope);
                return await SberModelListing.FormatAsync(service);
            });
        }
        else if (choice is "5" or "6" or "7" or "9")
        {
            var modelId = choice switch
            {
                "5" => "GigaChat-2-Pro",
                "6" => "GigaChat-2-Max",
                "9" => "GigaChat-3-Pro",
                _ => "GigaChat-3-Ultra"
            };
            await RunRecognitionAsync($"SBER {modelId.ToUpperInvariant()}", async () =>
            {
                var imagePath = ReadImagePath();
                var authorizationKey = secrets["Sber:AuthorizationKey"];
                var scope = secrets["Sber:Scope"];
                if (string.IsNullOrWhiteSpace(authorizationKey) || string.IsNullOrWhiteSpace(scope))
                    throw new InvalidOperationException("Set Sber:AuthorizationKey and Sber:Scope in .NET User Secrets.");
                var service = new SberGigaChatOcrService(httpClient, authorizationKey, scope, modelId);
                return await service.RecognizeAsync(imagePath);
            });
        }
        else if (choice == "1")
            await RunRecognitionAsync("YANDEX VISION OCR HANDWRITTEN",
                () =>
                {
                    var imagePath = ReadImagePath();
                    if (string.IsNullOrWhiteSpace(apiKey))
                        throw new InvalidOperationException("Set YANDEX_OCR_API_KEY or YandexOcr:ApiKey in User Secrets or appsettings.json.");
                    YandexQwenOcrService.EnsureNoVisionResponseCollision(imagePath);
                    var visionService = new YandexHandwrittenOcrService(httpClient, folderId, apiKey);
                    return visionService.RecognizeAsync(imagePath);
                }, apiKey);
        else
        {
            var model = QwenModelSelection.FromChoice(choice);
            await RunRecognitionAsync(model.Name,
                () =>
                {
                    var imagePath = ReadImagePath();
                    if (string.IsNullOrWhiteSpace(apiKey))
                        throw new InvalidOperationException("Set YANDEX_OCR_API_KEY or YandexOcr:ApiKey in User Secrets or appsettings.json.");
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

static string ReadImagePath()
{
    Console.Write("Image file path: ");
    var input = Console.ReadLine()?.Trim();
    if (input is { Length: >= 2 } && input[0] == '"' && input[^1] == '"')
        input = input[1..^1];
    if (string.IsNullOrWhiteSpace(input))
        throw new InvalidOperationException("An image file path is required.");

    var imagePath = Path.GetFullPath(input);
    if (!File.Exists(imagePath))
        throw new FileNotFoundException($"Image file not found: {imagePath}");
    return imagePath;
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
        Console.WriteLine("5. Sber GigaChat-2-Pro");
        Console.WriteLine("6. Sber GigaChat-2-Max");
        Console.WriteLine("7. Sber GigaChat-3-Ultra");
        Console.WriteLine("8. List available Sber models");
        Console.WriteLine("9. Sber GigaChat-3-Pro");
        Console.WriteLine("0. Exit");
        Console.WriteLine();
        Console.Write("Enter your choice: ");

        var choice = Console.ReadLine()?.Trim();
        if (choice is null or "0")
            return null;
        if (choice is "1" or "2" or "3" or "4" or "5" or "6" or "7" or "8" or "9")
            return choice;

        Console.WriteLine("Invalid choice. Enter 0, 1, 2, 3, 4, 5, 6, 7, 8, or 9.");
        Console.WriteLine();
    }
}

static async Task RunRecognitionAsync(string name, Func<Task<string>> recognize, string? apiKey = null)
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
        var message = string.IsNullOrEmpty(apiKey) ? ex.Message : ex.Message.Replace(apiKey, "[redacted]", StringComparison.Ordinal);
        Console.Error.WriteLine($"Error: {message}");
        Environment.ExitCode = 1;
    }

    Console.WriteLine();
}

public static class SberModelListing
{
    public static async Task<string> FormatAsync(SberGigaChatOcrService service)
    {
        var models = await service.ListModelsAsync();
        return models.Count == 0 ? "No models returned." : string.Join(Environment.NewLine, models.Select(model =>
            $"Model ID: {model.Id}"
            + (string.IsNullOrWhiteSpace(model.Name) ? "" : $"{Environment.NewLine}Model name: {model.Name}")
            + (string.IsNullOrWhiteSpace(model.Type) ? "" : $"{Environment.NewLine}Model type: {model.Type}")));
    }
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
