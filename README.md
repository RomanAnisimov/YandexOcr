# Yandex handwriting recognition comparison

This .NET 10 console application sends the same local JPEG or PNG image to Yandex Vision OCR and Qwen3.6-35B-A3B sequentially and prints their recognized text. The existing Vision request uses the `page` model.

1. Use a Yandex Cloud API key with permission to use both Vision OCR and the Qwen model in the configured folder. Do not commit real credentials. The current program uses values hardcoded in `Program.cs`; `YandexOcr.ApiKey` in `YandexOcr\appsettings.json` is used only if the hardcoded API key is empty. The program does not currently read `YANDEX_OCR_API_KEY`.

2. Set the folder ID and image path in `Program.cs`. Relative image paths are resolved from the current working directory.
3. From the solution directory, run:

   ```powershell
   dotnet run --project .\YandexOcr
   ```

Vision prints its HTTP status and saves its complete response as `<image-name>.json` in the current working directory. Qwen saves its complete response as `QwenResponse.json`. Each file is overwritten on a new response, including API errors; responses containing the API key are not saved. To avoid a filename collision, an image named `QwenResponse` cannot be used with Qwen. If either method fails, the other is still attempted, and the process exits with a nonzero status. The responses may contain sensitive image text; protect them accordingly. Requests send the image to Yandex Cloud and may incur charges.

See the [Yandex handwritten text recognition documentation](https://aistudio.yandex.ru/ru/docs/vision/operations/ocr/text-detection-handwritten).
