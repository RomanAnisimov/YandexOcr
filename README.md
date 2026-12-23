# Yandex handwriting recognition comparison

This .NET 10 console application lets you select Yandex Vision OCR, Qwen3.6-35B-A3B, Qwen4-35B-A3B, or GLM 5.4 to recognize a local JPEG or PNG image. The existing Vision request uses the `handwritten` model.

Qwen4 and GLM 5.4 image input support through Yandex AI Studio has not been verified. A mocked test does not establish support; if the API rejects an image, the application reports the HTTP status and API error without falling back to another model.

1. Use a Yandex Cloud API key with permission to use both Vision OCR and the Qwen model in the configured folder. Do not commit real credentials. The current program uses values hardcoded in `Program.cs`; `YandexOcr.ApiKey` in `YandexOcr\appsettings.json` is used only if the hardcoded API key is empty. The program does not currently read `YANDEX_OCR_API_KEY`.

2. Set the folder ID and image path in `Program.cs`. Relative image paths are resolved from the current working directory.
3. From the solution directory, run:

   ```powershell
   dotnet run --project .\YandexOcr
   ```

Choose a model from the menu, or enter `0` to exit. After each attempt, the menu reappears. Vision prints its HTTP status and saves its complete response as `<image-name>.json` in the current working directory. Qwen3.6, Qwen4, and GLM 5.4 save responses as `Qwen3.6Response.json`, `Qwen4Response.json`, and `Glm5.4Response.json`, respectively. Each file is overwritten on a new response from that model, including API errors; responses containing the API key are not saved. To avoid collisions with Vision output, images named `Qwen3.6Response`, `Qwen4Response`, or `Glm5.4Response` cannot be used. A failed attempt sets a nonzero exit status but does not prevent further selections. The responses may contain sensitive image text; protect them accordingly. Requests send the image to Yandex Cloud and may incur charges.

Both Qwen models and GLM 5.4 share these sampling settings, which do not affect Vision OCR:

```json
"Qwen": {
  "Temperature": 0.0,
  "TopP": 1.0,
  "TopK": null,
  "ThinkingMode": null,
  "ReasoningEffort": null
}
```

- `Temperature` controls sampling randomness; use a finite number from 0.0 to 1.0, inclusive.
- `TopP` controls nucleus sampling, limiting candidates by cumulative probability; use a finite number from 0.0 to 1.0, inclusive. The application uses this range as a provisional validation constraint: the Yandex API reference could not be accessed to independently confirm its bounds.
- `TopK` limits the number of candidate tokens. It is **experimental**: support for `top_k` with either Qwen model or GLM 5.4 through Yandex AI Studio Chat Completions has not been confirmed. Use `null` to disable it and omit it from the request (the default), or a positive 32-bit integer to send it. The API may reject or ignore it; requests are not retried without it.
- `ReasoningEffort` optionally sends `reasoning_effort` as `"low"`, `"medium"`, or `"high"`. Omit the setting or use `null` to omit the request property and leave behavior to the API. These levels request reasoning depth; neither `null` nor `"low"` is a command to disable thinking. Support and effect are model-specific, so the API may reject or ignore a level. The application does not retry or silently change the setting.
- `ThinkingMode` is an optional application setting, not an API field. Omit it or use `null` to leave thinking control unspecified; if `ReasoningEffort` is set, it is still sent independently. Both `true` and `false` currently cause a configuration error for Qwen3.6, Qwen4, and GLM 5.4 because explicit enable/disable control has not been verified for these models on this endpoint. No request is sent. When both `ThinkingMode` and `ReasoningEffort` are non-null, the configuration is rejected as a conflict. The checked-in `ReasoningEffort` is `"low"`; set it to `null` before configuring `ThinkingMode`.

The three sampling properties must be present; `ReasoningEffort` and `ThinkingMode` are optional. Invalid values are reported, not clamped or replaced. For `dotnet run`, edit `YandexOcr\appsettings.json` before running; the build copies it to the output directory. To change it without rebuilding, edit `appsettings.json` next to the executable and restart the application. The configuration is read once per application run. Changing sampling parameters does not guarantee better OCR accuracy.

Yandex's [Chat Completions SDK](https://github.com/yandex-cloud/yandex-ai-studio-sdk/blob/master/src/yandex_ai_studio_sdk/_chat/completions/model.py) sends `reasoning_effort`, and its [reasoning modes](https://github.com/yandex-cloud/yandex-ai-studio-sdk/blob/master/src/yandex_ai_studio_sdk/_chat/completions/config.py) list `low`, `medium`, and `high`, not `none`. Yandex's [recorded model catalog](https://github.com/yandex-ai-studio/opencode-plugin-yandex-ai-studio/blob/master/test/fixtures/aistudio/generated/models-codex.json), captured on [2026-12-09](https://github.com/yandex-ai-studio/opencode-plugin-yandex-ai-studio/blob/master/test/fixtures/aistudio/README.md), lists Qwen3.6 levels `none`, `medium`, and `high` (`none` is described as disabling reasoning), and GLM 5.4 levels `low`, `medium`, `high`, and `max`. Qwen4 is absent from that catalog. It is a historical snapshot from a different AI Studio endpoint, not proof of behavior on this application's endpoint. The full [Yandex reasoning documentation](https://aistudio.yandex.ru/docs/en/ai-studio/concepts/generation/chain-of-thought.html) was CAPTCHA-blocked; neither `none` nor explicit enable/disable behavior for these models could be confirmed on Chat Completions. This application therefore does not send `none` or offer explicit thinking control until support can be verified.

Yandex's [SDK extra-query example](https://github.com/yandex-cloud/yandex-ai-studio-sdk/blob/master/examples/sync/chat/extra_query.py) illustrates `top_p` and `top_k`, but does not establish model-specific support or validate the allowed values. GLM 5.4 support for `temperature`, `top_p`, and `top_k` through this endpoint could not be confirmed; the Yandex API documentation was unavailable behind a CAPTCHA when checked. The application sends the configured values unchanged and reports any rejection.

Run the dependency-free mocked HTTP and menu tests with:

```powershell
dotnet run --project .\YandexOcr.Tests
```

See the [Yandex handwritten text recognition documentation](https://aistudio.yandex.ru/ru/docs/vision/operations/ocr/text-detection-handwritten).
