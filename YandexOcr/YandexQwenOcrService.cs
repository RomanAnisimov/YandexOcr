using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class YandexQwenOcrService
{
    private const string Endpoint = "https://ai.api.cloud.yandex.net/v1/chat/completions";
    private const string Prompt = """
        Распознай весь рукописный текст на изображении.

        Правила:
        1. Сохраняй оригинальное написание.
        2. Не исправляй орфографические ошибки.
        3. Не добавляй отсутствующие слова.
        4. Сохраняй переносы строк.
        5. Если слово невозможно прочитать, используй [неразборчиво].
        6. Возвращай только распознанный текст.
        """;

    private readonly HttpClient httpClient;
    private readonly string folderId;
    private readonly string apiKey;
    private readonly string modelId;
    private readonly string responseFileName;
    private readonly double temperature;
    private readonly double topP;
    private readonly int? topK;
    private readonly string? reasoningEffort;

    public YandexQwenOcrService(HttpClient httpClient, string folderId, string apiKey, string modelId, double temperature, double topP, int? topK = null, string? reasoningEffort = null, bool? thinkingMode = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        var responseFileName = modelId switch
        {
            "qwen3.6-35b-a3b" => "Qwen3.6Response.json",
            "qwen4-35b-a3b" => "Qwen4Response.json",
            "glm-5.4" => "Glm5.4Response.json",
            _ => throw new ArgumentException("Unsupported multimodal model ID.", nameof(modelId))
        };
        if (!double.IsFinite(temperature) || temperature < 0 || temperature > 1)
            throw new ArgumentOutOfRangeException(nameof(temperature), "Qwen:Temperature must be a number between 0.0 and 1.0, inclusive.");
        if (!double.IsFinite(topP) || topP < 0 || topP > 1)
            throw new ArgumentOutOfRangeException(nameof(topP), "Qwen:TopP must be a number between 0.0 and 1.0, inclusive.");
        if (topK is <= 0)
            throw new ArgumentOutOfRangeException(nameof(topK), "Qwen:TopK must be null or a positive integer.");
        if (reasoningEffort is not (null or "low" or "medium" or "high"))
            throw new ArgumentException("Qwen:ReasoningEffort must be null, \"low\", \"medium\", or \"high\".", nameof(reasoningEffort));
        if (thinkingMode is not null && reasoningEffort is not null)
            throw new ArgumentException("Qwen:ThinkingMode and Qwen:ReasoningEffort cannot both be set; set one to null.", nameof(thinkingMode));
        if (thinkingMode is not null)
            throw new ArgumentException($"Qwen:ThinkingMode cannot be set for {modelId}: explicit thinking control is not verified for the Chat Completions API. Set it to null.", nameof(thinkingMode));
        this.httpClient = httpClient;
        this.folderId = folderId;
        this.apiKey = apiKey;
        this.modelId = modelId;
        this.responseFileName = responseFileName;
        this.temperature = temperature;
        this.topP = topP;
        this.topK = topK;
        this.reasoningEffort = reasoningEffort;
    }

    public async Task<string> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(imagePath))
            throw new FileNotFoundException($"Image file not found: {imagePath}");
        EnsureNoVisionResponseCollision(imagePath);

        var image = await File.ReadAllBytesAsync(imagePath, cancellationToken);
        var mimeType = GetImageMimeType(image);
        var payload = JsonSerializer.Serialize(new
        {
            model = $"gpt://{folderId}/{modelId}",
            temperature,
            top_p = topP,
            top_k = topK,
            reasoning_effort = reasoningEffort,
            messages = new[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = Prompt },
                        new { type = "image_url", image_url = new { url = $"data:{mimeType};base64,{Convert.ToBase64String(image)}" } }
                    }
                }
            }
        }, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
        try
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Api-Key", apiKey);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("The API key is not valid for an HTTP authorization header.");
        }
        request.Headers.Add("x-folder-id", folderId);
        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await httpClient.SendAsync(request, cancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        var modelFamily = modelId == "glm-5.4" ? "GLM" : "Qwen";
        if (responseBody.Contains(apiKey, StringComparison.Ordinal))
            throw new InvalidOperationException($"The {modelFamily} response contains the API key and was not saved.");

        await File.WriteAllTextAsync(responseFileName, responseBody, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var prefix = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? "Authentication or authorization failed"
                : $"Yandex {modelFamily} request failed";
            var detail = string.IsNullOrWhiteSpace(responseBody) ? "No error details were returned." : responseBody;
            throw new HttpRequestException($"{prefix} (HTTP {(int)response.StatusCode}): {detail}", null, response.StatusCode);
        }

        if (string.IsNullOrWhiteSpace(responseBody))
            throw new InvalidOperationException($"The {modelFamily} API returned an empty response.");

        try
        {
            using var json = JsonDocument.Parse(responseBody);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0
                || choices[0].ValueKind != JsonValueKind.Object
                || !choices[0].TryGetProperty("message", out var message)
                || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var content)
                || content.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException($"Invalid {modelFamily} response: choices[0].message.content is missing or is not a string.");

            var text = content.GetString();
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException($"The {modelFamily} model returned no recognized text.");
            return text;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Invalid {modelFamily} response: response is not valid JSON.", ex);
        }
    }

    public static void EnsureNoVisionResponseCollision(string imagePath)
    {
        var imageName = Path.GetFileNameWithoutExtension(imagePath);
        if (string.Equals(imageName, "Qwen3.6Response", StringComparison.OrdinalIgnoreCase)
            || string.Equals(imageName, "Qwen4Response", StringComparison.OrdinalIgnoreCase)
            || string.Equals(imageName, "Glm5.4Response", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The Vision response filename would collide with a multimodal response file.");
    }

    private static string GetImageMimeType(byte[] image)
    {
        if (image.Length >= 3 && image[0] == 0xff && image[1] == 0xd8 && image[2] == 0xff)
            return "image/jpeg";
        if (image.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }))
            return "image/png";
        throw new InvalidOperationException("Unsupported image format. Use a JPEG or PNG image.");
    }
}
