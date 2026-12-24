# Yandex handwriting recognition comparison

This .NET 10 console application lets you select Yandex Vision OCR, Qwen3.6-35B-A3B, Qwen4-35B-A3B, GLM 5.4, or Sber GigaChat-2-Pro, GigaChat-2-Max, GigaChat-3-Ultra, or GigaChat-3-Pro to recognize a local JPEG or PNG image. The existing Yandex Vision request uses the `handwritten` model.

Qwen4 and GLM 5.4 image input support through Yandex AI Studio has not been verified. A mocked test does not establish support; if the API rejects an image, the application reports the HTTP status and API error without falling back to another model.

1. For Yandex, use a Yandex Cloud API key with permission to use the selected model in the configured folder. Set it in User Secrets as `YandexOcr:ApiKey` (see below), in the `YANDEX_OCR_API_KEY` environment variable, or as `YandexOcr.ApiKey` in `YandexOcr\appsettings.json`, in that order of precedence: environment variable, User Secrets, then appsettings. Do not commit real credentials. The previously hardcoded Yandex API key is removed; revoke or rotate it if it was a real key.

2. Set the folder ID in `Program.cs`. After choosing an OCR model, enter an image file path; absolute and relative paths, including paths with spaces and paths enclosed in double quotes, are supported. Relative paths are resolved from the current working directory. Invalid or missing paths return to the menu.
3. From the solution directory, run:

   ```powershell
   dotnet run --project .\YandexOcr
   ```

Choose a model from the menu, or enter `0` to exit. After each attempt, the menu reappears. Vision prints its HTTP status and saves its complete response as `<image-name>.json` in the current working directory. Qwen3.6, Qwen4, and GLM 5.4 save responses as `Qwen3.6Response.json`, `Qwen4Response.json`, and `Glm5.4Response.json`, respectively. Each file is overwritten on a new response from that model, including API errors; responses containing the API key are not saved. To avoid collisions with Vision output, images named `Qwen3.6Response`, `Qwen4Response`, or `Glm5.4Response` cannot be used. A failed attempt sets a nonzero exit status but does not prevent further selections. The responses may contain sensitive image text; protect them accordingly. Requests send the image to Yandex Cloud and may incur charges.

## Sber GigaChat Vision

Configure the existing GigaChat **Authorization Key** and **Scope** in .NET User Secrets, from the solution directory:

```powershell
dotnet user-secrets --project .\YandexOcr set "Sber:AuthorizationKey" "<authorization-key>"
dotnet user-secrets --project .\YandexOcr set "Sber:Scope" "GIGACHAT_API_PERS"
```

Replace the placeholders with your own values; use the scope from your GigaChat project (`GIGACHAT_API_PERS`, `GIGACHAT_API_B2B`, or `GIGACHAT_API_CORP`). The ready-made authorization key already encodes Client ID and Client Secret, so neither needs to be configured separately. Do not enter real values into source files or commit them. User Secrets are stored outside the project but are **not encrypted**; protect the operating-system account and avoid exposing values in terminal history or process arguments. User Secrets are for development, not a production secret vault.

Optionally configure Yandex the same way:

```powershell
dotnet user-secrets --project .\YandexOcr set "YandexOcr:ApiKey" "<yandex-api-key>"
```

Run the application, select `5` for `GigaChat-2-Pro`, `6` for `GigaChat-2-Max`, `7` for `GigaChat-3-Ultra`, or `9` for `GigaChat-3-Pro`, and enter a JPEG or PNG image path. The selected model must be available to your account. Sber documents Ultra as available to individual users in Freemium; image input for Ultra has not been verified against the live API. The application uploads the image to GigaChat's private file storage and sends its ID with the strict transcription prompt and the selected model's generation settings. It prints the result and overwrites `<image-name>-sber-pro.txt`, `<image-name>-sber-max.txt`, `<image-name>-sber-ultra.txt`, or `<image-name>-sber-3-pro.txt`, respectively, in the current working directory with UTF-8 text. Results from other models and existing `<image-name>-sber.txt` files are left untouched. Uploaded files remain in GigaChat storage; see the file documentation for deletion. Protect recognized text and uploaded images; requests may incur charges. Sber enforces a 15 MB maximum per image.

`GigaChat-3-Pro` was returned by a successful live `GET /v1/models` call using the existing Sber credentials, but its image input support still requires live API verification. Model availability and mocked tests do not verify handwritten OCR support. If the API rejects image input, the application reports the HTTP status, does not save a recognition result, and does not silently fall back to another model. The mocked tests do not make live API requests.

Select `8` to list all models returned for the configured Sber account, including their IDs and any names or types supplied by the API. This can be used to check whether GigaChat Omni is available; listing it does not enable Omni recognition. No model list is saved.

TLS certificate validation remains enabled. If the Sber endpoints fail certificate validation, follow Sber's [certificate installation instructions](https://developers.sber.ru/docs/ru/gigachat/certificates) and your organization's trust policies; do not disable validation.

Official documentation: [OAuth and API URLs](https://developers.sber.ru/docs/ru/gigachat/api/reference/rest/gigachat-api), [file upload and image attachments](https://developers.sber.ru/docs/ru/gigachat/guides/working-with-files), [chat completions](https://developers.sber.ru/docs/ru/gigachat/api/reference/rest/post-chat), [GigaChat 2 Pro](https://developers.sber.ru/docs/ru/gigachat/models/gigachat-2-pro), [GigaChat 2 Max](https://developers.sber.ru/docs/ru/gigachat/models/gigachat-2-max), and [GigaChat 3 Ultra](https://developers.sber.ru/docs/ru/gigachat/models/gigachat-3-ultra).

## Per-model generation settings

Each chat model has its own section in `YandexOcr\appsettings.json`. The checked-in values preserve the previous behavior and do not affect Vision OCR:

```json
"YandexModels": {
  "qwen3.6-35b-a3b": { "Temperature": 0.0, "TopP": 1.0, "TopK": null, "ThinkingMode": null, "ReasoningEffort": "low" },
  "qwen4-35b-a3b": { "Temperature": 0.0, "TopP": 1.0, "TopK": null, "ThinkingMode": null, "ReasoningEffort": "low" },
  "glm-5.4": { "Temperature": 0.0, "TopP": 1.0, "TopK": null, "ThinkingMode": null, "ReasoningEffort": "low" }
},
"SberModels": {
  "GigaChat-2-Pro": { "Temperature": 0.1, "TopP": null, "MaxTokens": null, "RepetitionPenalty": null },
  "GigaChat-2-Max": { "Temperature": 0.1, "TopP": null, "MaxTokens": null, "RepetitionPenalty": null },
  "GigaChat-3-Ultra": { "Temperature": 0.1, "TopP": null, "MaxTokens": null, "RepetitionPenalty": null },
  "GigaChat-3-Pro": { "Temperature": 0.1, "TopP": null, "MaxTokens": null, "RepetitionPenalty": null }
}
```

For each Yandex model:

- `Temperature` controls sampling randomness; use a finite number from 0.0 to 1.0, inclusive.
- `TopP` controls nucleus sampling, limiting candidates by cumulative probability; use a finite number from 0.0 to 1.0, inclusive. The application uses this range as a provisional validation constraint: the Yandex API reference could not be accessed to independently confirm its bounds.
- `TopK` limits the number of candidate tokens. It is **experimental**: support for `top_k` with either Qwen model or GLM 5.4 through Yandex AI Studio Chat Completions has not been confirmed. Use `null` to disable it and omit it from the request (the default), or a positive 32-bit integer to send it. The API may reject or ignore it; requests are not retried without it.
- `ReasoningEffort` optionally sends `reasoning_effort` as `"low"`, `"medium"`, or `"high"`. Omit the setting or use `null` to omit the request property and leave behavior to the API. These levels request reasoning depth; neither `null` nor `"low"` is a command to disable thinking. Support and effect are model-specific, so the API may reject or ignore a level. The application does not retry or silently change the setting.
- `ThinkingMode` is an optional application setting, not an API field. Omit it or use `null` to leave thinking control unspecified; if `ReasoningEffort` is set, it is still sent independently. Both `true` and `false` currently cause a configuration error for Qwen3.6, Qwen4, and GLM 5.4 because explicit enable/disable control has not been verified for these models on this endpoint. No request is sent. When both `ThinkingMode` and `ReasoningEffort` are non-null, the configuration is rejected as a conflict. The checked-in `ReasoningEffort` is `"low"`; set it to `null` before configuring `ThinkingMode`.

For each Sber model:

- `Temperature` is required and must be finite and greater than zero. Sber's [API schema](https://developers.sber.ru/docs/files/openapi/gigachat/api.yml) describes values above 2 as excessively random, but does not specify a maximum.
- `TopP` is optional: use `null` or a finite number between 0 and 1, inclusive. When configured, the request sends `top_p` and omits `temperature`; otherwise it sends `temperature`.
- `MaxTokens` is optional: use `null` or a positive 32-bit integer to send `max_tokens`.
- `RepetitionPenalty` is optional: use `null` or a finite number greater than zero to send `repetition_penalty`. Sber describes `1.0` as neutral.

Omitted or `null` optional Sber settings are omitted from the request. With all three null, the request uses the previous temperature-only behavior.

The selected model's section must exist; Yandex's three sampling properties and Sber's `Temperature` must be present. Yandex `ReasoningEffort` and `ThinkingMode` are optional. Invalid or missing settings are reported before any API request, not clamped, replaced, or borrowed from another model. The former shared `Qwen` section is no longer read; migrate any customized values to the appropriate model sections. Model listing does not require generation settings.

For `dotnet run`, edit `YandexOcr\appsettings.json` before running; the build copies it to the output directory. To change it without rebuilding, edit `appsettings.json` next to the executable and restart the application. The configuration is read once per application run. Changing sampling parameters does not guarantee better OCR accuracy.

Yandex's [Chat Completions SDK](https://github.com/yandex-cloud/yandex-ai-studio-sdk/blob/master/src/yandex_ai_studio_sdk/_chat/completions/model.py) sends `reasoning_effort`, and its [reasoning modes](https://github.com/yandex-cloud/yandex-ai-studio-sdk/blob/master/src/yandex_ai_studio_sdk/_chat/completions/config.py) list `low`, `medium`, and `high`, not `none`. Yandex's [recorded model catalog](https://github.com/yandex-ai-studio/opencode-plugin-yandex-ai-studio/blob/master/test/fixtures/aistudio/generated/models-codex.json), captured on [2026-12-09](https://github.com/yandex-ai-studio/opencode-plugin-yandex-ai-studio/blob/master/test/fixtures/aistudio/README.md), lists Qwen3.6 levels `none`, `medium`, and `high` (`none` is described as disabling reasoning), and GLM 5.4 levels `low`, `medium`, `high`, and `max`. Qwen4 is absent from that catalog. It is a historical snapshot from a different AI Studio endpoint, not proof of behavior on this application's endpoint. The full [Yandex reasoning documentation](https://aistudio.yandex.ru/docs/en/ai-studio/concepts/generation/chain-of-thought.html) was CAPTCHA-blocked; neither `none` nor explicit enable/disable behavior for these models could be confirmed on Chat Completions. This application therefore does not send `none` or offer explicit thinking control until support can be verified.

Yandex's [SDK extra-query example](https://github.com/yandex-cloud/yandex-ai-studio-sdk/blob/master/examples/sync/chat/extra_query.py) illustrates `top_p` and `top_k`, but does not establish model-specific support or validate the allowed values. In a text-only live audit on 2026-12-24, all three Yandex models accepted requests with `temperature=0.0`, `top_p=1.0`, and `reasoning_effort="low"`; all four Sber models accepted `temperature=0.1` and separate requests combining `top_p=1.0`, `max_tokens=64`, and `repetition_penalty=1.0`. HTTP 200 does not establish that parameters affect generation or that image input is supported. Yandex `top_k` support remains unverified. The application sends selected request values unchanged and reports any rejection.

Run the dependency-free mocked HTTP and menu tests with:

```powershell
dotnet run --project .\YandexOcr.Tests
```

See the [Yandex handwritten text recognition documentation](https://aistudio.yandex.ru/ru/docs/vision/operations/ocr/text-detection-handwritten).
