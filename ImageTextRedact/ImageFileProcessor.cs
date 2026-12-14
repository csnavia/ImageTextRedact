internal sealed class ImageFileProcessor
{
    private static readonly HashSet<string> OcrExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bmp", ".heif", ".jpeg", ".jpg", ".pdf", ".png", ".tif", ".tiff"
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".csv"
    };

    private readonly string inputFolder;
    private readonly string outputFolder;
    private readonly AzureDocumentOcrService ocrService;
    private readonly AzurePiiRedactionService piiRedactionService;

    public ImageFileProcessor(
        string inputFolder,
        string outputFolder,
        AzureDocumentOcrService ocrService,
        AzurePiiRedactionService piiRedactionService)
    {
        this.inputFolder = inputFolder;
        this.outputFolder = outputFolder;
        this.ocrService = ocrService;
        this.piiRedactionService = piiRedactionService;
    }

    public IReadOnlyList<string> GetFiles() => Directory
        .EnumerateFiles(inputFolder, "*", SearchOption.TopDirectoryOnly)
        .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public static bool IsProcessable(string path)
    {
        var extension = Path.GetExtension(path);
        return OcrExtensions.Contains(extension) || TextExtensions.Contains(extension);
    }

    public static bool IsTextFile(string path) => TextExtensions.Contains(Path.GetExtension(path));

    public async Task ProcessAsync(string sourcePath, bool redactPii, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(outputFolder);
        var isTextFile = IsTextFile(sourcePath);
        if (isTextFile && !redactPii)
        {
            Console.WriteLine($"Skipped: {Path.GetFileName(sourcePath)}");
            return;
        }

        string extractedText;
        if (isTextFile)
        {
            Console.WriteLine($"Reading {Path.GetFileName(sourcePath)} locally...");
            extractedText = await File.ReadAllTextAsync(sourcePath, cancellationToken);
        }
        else
        {
            Console.WriteLine($"Sending {Path.GetFileName(sourcePath)} to Azure AI Document Intelligence...");
            extractedText = await ocrService.ExtractTextAsync(sourcePath, cancellationToken);

            var extractedPath = Path.Combine(outputFolder, $"{Path.GetFileName(sourcePath)}_extracted.txt");
            await File.WriteAllTextAsync(extractedPath, extractedText, cancellationToken);
            Console.WriteLine($"Created: {extractedPath}");
        }

        if (!redactPii)
        {
            return;
        }

        var sourceName = Path.GetFileName(sourcePath);
        Console.WriteLine($"Sending {sourceName} text to Azure AI Language PII detection...");
        var redactedText = await piiRedactionService.RedactAsync(extractedText, cancellationToken);
        var redactedPath = Path.Combine(outputFolder, $"{sourceName}_redacted.txt");
        await File.WriteAllTextAsync(redactedPath, redactedText, cancellationToken);
        Console.WriteLine($"Created: {redactedPath}");
    }
}
