using System.Text.Json;

public sealed record YandexChatSettings(double Temperature, double TopP, int? TopK = null, string? ReasoningEffort = null, bool? ThinkingMode = null)
{
    public static YandexChatSettings Load(JsonElement root, string modelId)
    {
        var path = $"YandexModels:{modelId}";
        if (!root.TryGetProperty("YandexModels", out var models) || models.ValueKind != JsonValueKind.Object
            || !models.TryGetProperty(modelId, out var model) || model.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"{path} must be configured as an object.");

        if (!model.TryGetProperty("Temperature", out var temperatureValue)
            || temperatureValue.ValueKind != JsonValueKind.Number || !temperatureValue.TryGetDouble(out var temperature))
            throw new InvalidOperationException($"{path}:Temperature must be a number between 0.0 and 1.0, inclusive.");
        if (!model.TryGetProperty("TopP", out var topPValue)
            || topPValue.ValueKind != JsonValueKind.Number || !topPValue.TryGetDouble(out var topP))
            throw new InvalidOperationException($"{path}:TopP must be a number between 0.0 and 1.0, inclusive.");
        if (!model.TryGetProperty("TopK", out var topKValue)
            || (topKValue.ValueKind != JsonValueKind.Null
                && (topKValue.ValueKind != JsonValueKind.Number || !topKValue.TryGetInt32(out _))))
            throw new InvalidOperationException($"{path}:TopK must be null or a positive integer.");
        int? topK = topKValue.ValueKind == JsonValueKind.Null ? null : topKValue.GetInt32();

        bool? thinkingMode = null;
        if (model.TryGetProperty("ThinkingMode", out var thinkingValue))
            thinkingMode = thinkingValue.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new InvalidOperationException($"{path}:ThinkingMode must be null, true, or false.")
            };

        string? reasoningEffort = null;
        if (model.TryGetProperty("ReasoningEffort", out var reasoningValue))
        {
            if (reasoningValue.ValueKind is not (JsonValueKind.Null or JsonValueKind.String))
                throw new InvalidOperationException($"{path}:ReasoningEffort must be null, \"low\", \"medium\", or \"high\".");
            reasoningEffort = reasoningValue.GetString();
        }

        var settings = new YandexChatSettings(temperature, topP, topK, reasoningEffort, thinkingMode);
        settings.Validate(modelId);
        return settings;
    }

    public void Validate(string modelId)
    {
        var path = $"YandexModels:{modelId}";
        if (!double.IsFinite(Temperature) || Temperature < 0 || Temperature > 1)
            throw new ArgumentOutOfRangeException("temperature", $"{path}:Temperature must be a number between 0.0 and 1.0, inclusive.");
        if (!double.IsFinite(TopP) || TopP < 0 || TopP > 1)
            throw new ArgumentOutOfRangeException("topP", $"{path}:TopP must be a number between 0.0 and 1.0, inclusive.");
        if (TopK is <= 0)
            throw new ArgumentOutOfRangeException("topK", $"{path}:TopK must be null or a positive integer.");
        if (ReasoningEffort is not (null or "low" or "medium" or "high"))
            throw new ArgumentException($"{path}:ReasoningEffort must be null, \"low\", \"medium\", or \"high\".", "reasoningEffort");
        if (ThinkingMode is not null && ReasoningEffort is not null)
            throw new ArgumentException($"{path}:ThinkingMode and {path}:ReasoningEffort cannot both be set; set one to null.", "thinkingMode");
        if (ThinkingMode is not null)
            throw new ArgumentException($"{path}:ThinkingMode cannot be set for {modelId}: explicit thinking control is not verified for the Chat Completions API. Set it to null.", "thinkingMode");
    }
}

public sealed record SberChatSettings(double Temperature)
{
    public static SberChatSettings Load(JsonElement root, string modelId)
    {
        var path = $"SberModels:{modelId}";
        if (!root.TryGetProperty("SberModels", out var models) || models.ValueKind != JsonValueKind.Object
            || !models.TryGetProperty(modelId, out var model) || model.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException($"{path} must be configured as an object.");
        if (!model.TryGetProperty("Temperature", out var value)
            || value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var temperature))
            throw new InvalidOperationException($"{path}:Temperature must be a finite number greater than 0.");
        var settings = new SberChatSettings(temperature);
        settings.Validate(modelId);
        return settings;
    }

    public void Validate(string modelId)
    {
        if (!double.IsFinite(Temperature) || Temperature <= 0)
            throw new ArgumentOutOfRangeException("temperature", $"SberModels:{modelId}:Temperature must be a finite number greater than 0.");
    }
}
