# Yandex Vision OCR: handwritten text

This .NET 10 console application sends a local JPEG or PNG image to Yandex Vision OCR using the `handwritten` model and prints the recognized text.

1. Create a Yandex Cloud API key for a service account with permission to use Vision OCR in the configured folder. Configure the key in PowerShell without putting it in source control:

   ```powershell
   $env:YANDEX_OCR_API_KEY = "your-api-key"
   ```

   Alternatively, set `YandexOcr.ApiKey` in `YandexOcr\appsettings.json`; do not commit a real key. The environment variable takes precedence when nonempty.
2. Set `YandexOcr.FolderId` and `YandexOcr.ImagePath` in `YandexOcr\appsettings.json`. Relative image paths are resolved from the current working directory. For example, put `Sample.jpg` in the solution directory, or use an absolute path (escape backslashes in JSON).
3. From the solution directory, run:

   ```powershell
   dotnet run --project .\YandexOcr
   ```

The HTTP status is printed to the console. The complete response is saved as `OcrResponse.json` in the current working directory and overwritten on each response, including API errors. If a response contains the API key, it is not saved or displayed. The response may contain sensitive image text; protect it accordingly. Requests send the image to Yandex Cloud and may incur charges.

See the [Yandex handwritten text recognition documentation](https://aistudio.yandex.ru/ru/docs/vision/operations/ocr/text-detection-handwritten).
