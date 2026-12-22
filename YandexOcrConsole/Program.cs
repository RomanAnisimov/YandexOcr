using System.Text;
using System.Text.Json;

File.WriteAllText(@"D:\Temp\1.txt", "xzssfsdfsdf");

foreach (var file in Directory.GetFiles(@"D:\Temp"))
{
    Console.WriteLine(file);
}

System.Diagnostics.Process.Start(
    new System.Diagnostics.ProcessStartInfo
    {
        FileName = "explorer.exe",
        Arguments = "/select,\"D:\\Temp\\1.txt\"",
        UseShellExecute = true
    });

//----------


string path = @"D:\Temp\1.txt";

File.WriteAllText(path, "aaaa");

bool exists = File.Exists(path);
string fullPath = Path.GetFullPath(path);
string directory = Environment.CurrentDirectory;

Console.WriteLine($"Exists: {exists}");
Console.WriteLine($"FullPath: {fullPath}");
Console.WriteLine($"CurrentDirectory: {directory}");

if (exists)
{
    Console.WriteLine($"Content: {File.ReadAllText(path)}");
}

return;


Console.OutputEncoding = Encoding.UTF8;

try
{
    var configPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
    using var config = JsonDocument.Parse(await File.ReadAllTextAsync(configPath));
    var settings = config.RootElement.GetProperty("YandexOcr");
    var folderId = "b1gst25uegdluvmgg6kr";
    var imagePath = "lot-13-belyj-min.jpg";
    var apiKey = "AQVN34arYu6Au41zJEcD1sixxB_snEb3wNOQ6lhk";
    if (string.IsNullOrWhiteSpace(apiKey))
        apiKey = settings.GetProperty("ApiKey").GetString();

    if (string.IsNullOrWhiteSpace(apiKey))
        throw new InvalidOperationException("Set YANDEX_OCR_API_KEY or YandexOcr:ApiKey in appsettings.json.");
    if (string.IsNullOrWhiteSpace(folderId))
        throw new InvalidOperationException("YandexOcr:FolderId is missing in appsettings.json.");
    if (string.IsNullOrWhiteSpace(imagePath))
        throw new InvalidOperationException("YandexOcr:ImagePath is missing in appsettings.json.");

    Console.WriteLine($"Image: {imagePath}");
    Console.WriteLine();
    Console.WriteLine("Recognizing handwritten text...");
    Console.WriteLine();

    using var httpClient = new HttpClient();
    var service = new YandexHandwrittenOcrService(httpClient, folderId, apiKey);
    var text = await service.RecognizeAsync(imagePath);

    Console.WriteLine("Recognized text:");
    Console.WriteLine("---------------------------");
    Console.WriteLine(text);
    Console.WriteLine("---------------------------");
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
                           or InvalidOperationException or HttpRequestException or TaskCanceledException
                           or KeyNotFoundException or ArgumentException)
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    Environment.ExitCode = 1;
}
