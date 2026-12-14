internal sealed class ImageFileProcessor
{
    private readonly HashSet<string> ocrExtensions;
    private readonly HashSet<string> textExtensions;
    private readonly string inputFolder;
    private readonly string outputFolder;
    private readonly AzureDocumentOcrService ocrService;
    private readonly AzurePiiRedactionService piiRedactionService;

    public ImageFileProcessor(
        string inputFolder,
        string outputFolder,
        IEnumerable<string> ocrExtensions,
        IEnumerable<string> textExtensions,
        AzureDocumentOcrService ocrService,
        AzurePiiRedactionService piiRedactionService)
    {
        this.inputFolder = inputFolder;
        this.outputFolder = outputFolder;
        this.ocrExtensions = NormalizeExtensions(ocrExtensions, nameof(ocrExtensions));
        this.textExtensions = NormalizeExtensions(textExtensions, nameof(textExtensions));
        if (this.ocrExtensions.Count == 0 && this.textExtensions.Count == 0)
        {
            throw new ArgumentException("Configure at least one OCR or text extension.");
        }

        if (this.ocrExtensions.Overlaps(this.textExtensions))
        {
            throw new ArgumentException("OCR and text extension lists must not contain the same extension.");
        }

        this.ocrService = ocrService;
        this.piiRedactionService = piiRedactionService;
    }

    public string SupportedExtensions => string.Join(", ", ocrExtensions.Concat(textExtensions).Order());

    public IReadOnlyList<string> GetFiles() => Directory
        .EnumerateFiles(inputFolder, "*", SearchOption.TopDirectoryOnly)
        .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public bool IsProcessable(string path)
    {
        var extension = Path.GetExtension(path);
        return ocrExtensions.Contains(extension) || textExtensions.Contains(extension);
    }

    public bool IsTextFile(string path) => textExtensions.Contains(Path.GetExtension(path));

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

    private static HashSet<string> NormalizeExtensions(IEnumerable<string> extensions, string settingName)
    {
        var normalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var configuredExtension in extensions)
        {
            var extension = configuredExtension.Trim();
            if (extension.Length == 0)
            {
                continue;
            }

            if (extension.Contains('/') || extension.Contains('\\') || extension.Contains(".."))
            {
                throw new ArgumentException($"Invalid extension '{configuredExtension}' in {settingName}.");
            }

            normalized.Add(extension.StartsWith('.') ? extension : $".{extension}");
        }

        return normalized;
    }
}
