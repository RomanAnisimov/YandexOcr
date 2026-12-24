using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed class SberGigaChatOcrService
{
    private const string Prompt = """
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
    private readonly HttpClient httpClient;
    private readonly string authorizationKey;
    private readonly string scope;
    private readonly string modelId;
    private readonly string outputSuffix;

    public SberGigaChatOcrService(HttpClient httpClient, string authorizationKey, string scope, string modelId = "GigaChat-2-Pro")
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(authorizationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        outputSuffix = modelId switch
        {
            "GigaChat-2-Pro" => "-sber-pro.txt",
            "GigaChat-2-Max" => "-sber-max.txt",
            "GigaChat-3-Ultra" => "-sber-ultra.txt",
            "GigaChat-3-Pro" => "-sber-3-pro.txt",
            _ => throw new ArgumentException("Unsupported GigaChat model.", nameof(modelId))
        };
        this.httpClient = httpClient;
        this.authorizationKey = authorizationKey;
        this.scope = scope;
        this.modelId = modelId;
    }

    public async Task<string> RecognizeAsync(string imagePath, SberChatSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate(modelId);
        if (!File.Exists(imagePath))
            throw new FileNotFoundException($"Image file not found: {imagePath}");

        var imageInfo = new FileInfo(imagePath);
        if (imageInfo.Length > 15 * 1024 * 1024)
            throw new InvalidOperationException("The image exceeds the GigaChat 15 MB limit.");
        var image = await File.ReadAllBytesAsync(imagePath, cancellationToken);
        if (image.Length > 15 * 1024 * 1024)
            throw new InvalidOperationException("The image exceeds the GigaChat 15 MB limit.");
        var mimeType = image.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ? "image/jpeg"
            : image.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }) ? "image/png"
            : throw new InvalidOperationException("Unsupported image format. Use a JPEG or PNG image.");

        var (bearer, token) = await AuthenticateAsync(cancellationToken);

        using var uploadRequest = new HttpRequestMessage(HttpMethod.Post, "https://api.giga.chat/v1/files");
        uploadRequest.Headers.Authorization = bearer;
        var multipart = new MultipartFormDataContent();
        uploadRequest.Content = multipart;
        multipart.Add(new StringContent("general"), "purpose");
        var imageContent = new ByteArrayContent(image);
        imageContent.Headers.ContentType = new MediaTypeHeaderValue(mimeType);
        multipart.Add(imageContent, "file", Path.GetFileName(imagePath));
        var uploadBody = await SendAsync(uploadRequest, "image upload", cancellationToken);
        var fileId = ReadString(uploadBody, "image upload", "id");

        using var chatRequest = new HttpRequestMessage(HttpMethod.Post, "https://api.giga.chat/v1/chat/completions");
        chatRequest.Headers.Authorization = bearer;
        var payload = JsonSerializer.Serialize(new
        {
            model = modelId,
            temperature = settings.TopP is null ? (double?)settings.Temperature : null,
            top_p = settings.TopP,
            max_tokens = settings.MaxTokens,
            repetition_penalty = settings.RepetitionPenalty,
            messages = new[] { new { role = "user", content = Prompt, attachments = new[] { fileId } } }
        }, new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });
        chatRequest.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        var chatBody = await SendAsync(chatRequest, "recognition", cancellationToken);

        string text;
        try
        {
            using var json = JsonDocument.Parse(chatBody);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0 || choices[0].ValueKind != JsonValueKind.Object
                || !choices[0].TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(content.GetString()))
                throw new InvalidOperationException("Invalid GigaChat recognition response: recognized text is missing.");
            if (choices[0].TryGetProperty("finish_reason", out var reason)
                && reason.ValueKind == JsonValueKind.String && reason.GetString() == "length")
                throw new InvalidOperationException("GigaChat truncated the recognition response.");
            text = content.GetString()!;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Invalid GigaChat recognition response: response is not valid JSON.", ex);
        }

        if (ContainsCredential(text, token))
            throw new InvalidOperationException("The GigaChat response contains a credential and was not saved.");

        var outputPath = Path.GetFileNameWithoutExtension(imagePath) + outputSuffix;
        if (string.Equals(Path.GetFullPath(imagePath), Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The output path would overwrite the image.");
        await File.WriteAllTextAsync(outputPath, text, new UTF8Encoding(false), cancellationToken);
        return text;
    }

    public async Task<IReadOnlyList<(string Id, string? Name, string? Type)>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        var (bearer, token) = await AuthenticateAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.giga.chat/v1/models");
        request.Headers.Authorization = bearer;
        var body = await SendAsync(request, "model listing", cancellationToken);
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException("Invalid GigaChat model listing response: model list is missing or invalid.");

            var models = new List<(string Id, string? Name, string? Type)>();
            foreach (var item in data.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(id.GetString()))
                    throw new InvalidOperationException("Invalid GigaChat model listing response: model ID is missing.");
                var name = item.TryGetProperty("name", out var nameValue) && nameValue.ValueKind == JsonValueKind.String
                    ? nameValue.GetString() : null;
                var type = item.TryGetProperty("type", out var typeValue) && typeValue.ValueKind == JsonValueKind.String
                    ? typeValue.GetString() : null;
                var modelId = id.GetString()!;
                if (ContainsCredential(modelId, token) || (name is not null && ContainsCredential(name, token))
                    || (type is not null && ContainsCredential(type, token)))
                    throw new InvalidOperationException("The GigaChat model listing contains a credential and was not displayed.");
                models.Add((modelId, name, type));
            }
            return models;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("Invalid GigaChat model listing response: response is not valid JSON.", ex);
        }
    }

    private async Task<(AuthenticationHeaderValue Bearer, string Token)> AuthenticateAsync(CancellationToken cancellationToken)
    {
        using var tokenRequest = new HttpRequestMessage(HttpMethod.Post, "https://ngw.devices.sberbank.ru:9443/api/v2/oauth");
        try
        {
            tokenRequest.Headers.Authorization = new AuthenticationHeaderValue("Basic", authorizationKey);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Sber:AuthorizationKey is not valid for an HTTP authorization header.");
        }
        tokenRequest.Headers.Add("RqUID", Guid.NewGuid().ToString());
        tokenRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        tokenRequest.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["scope"] = scope });
        var tokenBody = await SendAsync(tokenRequest, "authentication", cancellationToken);
        var token = ReadString(tokenBody, "authentication", "access_token");
        AuthenticationHeaderValue bearer;
        try
        {
            bearer = new AuthenticationHeaderValue("Bearer", token);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Invalid GigaChat authentication response: access token is not valid for an HTTP header.");
        }

        return (bearer, token);
    }

    private bool ContainsCredential(string text, string token)
    {
        if (text.Contains(authorizationKey, StringComparison.Ordinal) || text.Contains(token, StringComparison.Ordinal))
            return true;
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authorizationKey));
            var separator = decoded.IndexOf(':');
            return separator >= 0 && separator < decoded.Length - 1
                && text.Contains(decoded[(separator + 1)..], StringComparison.Ordinal);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private async Task<string> SendAsync(HttpRequestMessage request, string stage, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new HttpRequestException($"GigaChat {stage}: network request failed.");
        }
        catch (IOException)
        {
            throw new IOException($"GigaChat {stage}: network request failed.");
        }
        catch (OperationCanceledException)
        {
            throw new TaskCanceledException($"GigaChat {stage}: request timed out or was canceled.");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var kind = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? "authentication or authorization failed" : "request failed";
                throw new HttpRequestException($"GigaChat {stage}: {kind} (HTTP {(int)response.StatusCode}).", null, response.StatusCode);
            }
            try
            {
                return await response.Content.ReadAsStringAsync(cancellationToken);
            }
            catch (HttpRequestException)
            {
                throw new HttpRequestException($"GigaChat {stage}: failed to read response.");
            }
            catch (IOException)
            {
                throw new IOException($"GigaChat {stage}: failed to read response.");
            }
            catch (OperationCanceledException)
            {
                throw new TaskCanceledException($"GigaChat {stage}: request timed out or was canceled.");
            }
        }
    }

    private static string ReadString(string body, string stage, string property)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()))
                return value.GetString()!;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException($"Invalid GigaChat {stage} response: response is not valid JSON.", ex);
        }
        throw new InvalidOperationException($"Invalid GigaChat {stage} response: {property} is missing.");
    }
}
