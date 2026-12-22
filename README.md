# Yandex handwriting recognition comparison

This .NET 10 console application lets you select Yandex Vision OCR or Qwen3.6-35B-A3B to recognize a local JPEG or PNG image. The existing Vision request uses the `page` model.

1. Use a Yandex Cloud API key with permission to use both Vision OCR and the Qwen model in the configured folder. Do not commit real credentials. The current program uses values hardcoded in `Program.cs`; `YandexOcr.ApiKey` in `YandexOcr\appsettings.json` is used only if the hardcoded API key is empty. The program does not currently read `YANDEX_OCR_API_KEY`.

2. Set the folder ID and image path in `Program.cs`. Relative image paths are resolved from the current working directory.
3. From the solution directory, run:

   ```powershell
   dotnet run --project .\YandexOcr
   ```

Choose a model from the menu, or enter `0` to exit. After each attempt, the menu reappears. Vision prints its HTTP status and saves its complete response as `<image-name>.json` in the current working directory. Qwen saves its complete response as `QwenResponse.json`. Each file is overwritten on a new response, including API errors; responses containing the API key are not saved. To avoid a filename collision, an image named `QwenResponse` cannot be used with Qwen. A failed attempt sets a nonzero exit status but does not prevent further selections. The responses may contain sensitive image text; protect them accordingly. Requests send the image to Yandex Cloud and may incur charges.

Qwen's temperature is configured separately and does not affect Vision OCR:

```json
"Qwen": {
  "Temperature": 0.0
}
```

Set `Temperature` to a number from 0.0 to 1.0, inclusive. For `dotnet run`, edit `YandexOcr\appsettings.json` before running; the build copies it to the output directory. To change it without rebuilding, edit `appsettings.json` next to the executable and restart the application. The configuration is read once per application run. Changing temperature does not guarantee better OCR accuracy.

See the [Yandex handwritten text recognition documentation](https://aistudio.yandex.ru/ru/docs/vision/operations/ocr/text-detection-handwritten).
