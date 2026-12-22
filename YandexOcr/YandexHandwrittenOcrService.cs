using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

public sealed class YandexHandwrittenOcrService
{
    private const string Endpoint = "https://ai.api.cloud.yandex.net/ocr/v1/recognizeText";
    private readonly HttpClient httpClient;
    private readonly string folderId;
    private readonly string apiKey;

    public YandexHandwrittenOcrService(HttpClient httpClient, string folderId, string apiKey)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(folderId);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        this.httpClient = httpClient;
        this.folderId = folderId;
        this.apiKey = apiKey;
    }

    public async Task<string> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(imagePath))
            throw new FileNotFoundException($"Image file not found: {imagePath}");

        var image = await File.ReadAllBytesAsync(imagePath, cancellationToken);
        var mimeType = GetImageFormat(image);
        var payload = JsonSerializer.Serialize(new
        {
            mimeType,
            languageCodes = new[] { "ru", "en" },
            model = "handwritten",
            content = Convert.ToBase64String(image)
        });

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
        Console.WriteLine($"HTTP status: {(int)response.StatusCode}");
        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        if (responseBody.Contains(apiKey, StringComparison.Ordinal))
            throw new InvalidOperationException("The OCR response contains the API key and was not saved.");

        var resFileName = Path.GetFileNameWithoutExtension(imagePath) + ".json";
        await File.WriteAllTextAsync(resFileName, responseBody, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var detail = GetErrorMessage(responseBody).Replace(apiKey, "[redacted]", StringComparison.Ordinal);
            var prefix = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? "Authentication or authorization failed"
                : "Yandex OCR request failed";
            throw new HttpRequestException($"{prefix}: {detail}", null, response.StatusCode);
        }

        try
        {
            using var json = JsonDocument.Parse(responseBody);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("result", out var result)
                || result.ValueKind != JsonValueKind.Object
                || !result.TryGetProperty("textAnnotation", out var annotation)
                || annotation.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Invalid OCR response: result.textAnnotation is missing.");

            if (!annotation.TryGetProperty("fullText", out var fullText))
                return string.Empty;
            if (fullText.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException("Invalid OCR response: fullText is not a string.");
            return fullText.GetString()!;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Invalid OCR response: response is not valid JSON.", ex);
        }
    }

    private static string GetImageFormat(byte[] image)
    {
        if (image.Length >= 3 && image[0] == 0xff && image[1] == 0xd8 && image[2] == 0xff)
            return "JPEG";
        if (image.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }))
            return "PNG";
        throw new InvalidOperationException("Unsupported image format. Use a JPEG or PNG image.");
    }

    private static string GetErrorMessage(string responseBody)
    {
        try
        {
            using var json = JsonDocument.Parse(responseBody);
            var root = json.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                    return message.GetString()!;
                if (root.TryGetProperty("error", out var error))
                {
                    if (error.ValueKind == JsonValueKind.String)
                        return error.GetString()!;
                    if (error.ValueKind == JsonValueKind.Object
                        && error.TryGetProperty("message", out message) && message.ValueKind == JsonValueKind.String)
                        return message.GetString()!;
                }
            }
        }
        catch (JsonException)
        {
            // Some HTTP errors are returned as plain text rather than JSON.
        }

        return string.IsNullOrWhiteSpace(responseBody) ? "No error details were returned." : responseBody;
    }
}
