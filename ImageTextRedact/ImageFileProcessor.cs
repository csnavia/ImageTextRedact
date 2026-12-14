internal sealed class ImageFileProcessor
{
    private readonly bool createRedactionReport;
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
        AzurePiiRedactionService piiRedactionService,
        bool createRedactionReport = true)
    {
        this.createRedactionReport = createRedactionReport;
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
        var redaction = await piiRedactionService.RedactAsync(extractedText, cancellationToken);
        var redactedPath = Path.Combine(outputFolder, $"{sourceName}_redacted.txt");
        await File.WriteAllTextAsync(redactedPath, redaction.Text, cancellationToken);
        Console.WriteLine($"Created: {redactedPath}");

        if (createRedactionReport)
        {
            var reportPath = Path.Combine(outputFolder, $"{sourceName}_redaction_report.txt");
            await File.WriteAllTextAsync(
                reportPath,
                BuildReport(sourceName, Path.GetFileName(redactedPath), redaction.Findings),
                cancellationToken);
            Console.WriteLine($"Created: {reportPath}");
        }
    }

    private static string BuildReport(
        string sourceName,
        string redactedName,
        IReadOnlyList<RedactionFinding> findings)
    {
        var report = new System.Text.StringBuilder();
        report.AppendLine("Redaction Score Report");
        report.AppendLine("======================");
        report.AppendLine($"Source file: {sourceName}");
        report.AppendLine($"Redacted output: {redactedName}");
        report.AppendLine();
        report.AppendLine("#   Category                 Detection source    Confidence  Location*");
        for (var index = 0; index < findings.Count; index++)
        {
            var finding = findings[index];
            var source = finding.Source == RedactionSource.AzureAiLanguage ? "Azure AI Language" : "Pattern match";
            var confidence = finding.Confidence?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "N/A";
            var location = finding.Start is int start && finding.Length is int length
                ? $"Characters {start}-{start + length - 1}"
                : "N/A";
            report.AppendLine(
                $"{index + 1,-3} {finding.Category,-24} {source,-19} {confidence,-11} {location}");
        }

        var azureCount = findings.Count(finding => finding.Source == RedactionSource.AzureAiLanguage);
        report.AppendLine();
        report.AppendLine($"Total redactions: {findings.Count}");
        report.AppendLine($"Azure-detected:   {azureCount}");
        report.AppendLine($"Pattern-matched:  {findings.Count - azureCount}");
        report.AppendLine();
        report.AppendLine("* Locations are zero-based character ranges in the extracted text before redaction.");
        report.AppendLine("  Pattern matches run after Azure redaction, so they have no location or confidence score.");
        report.AppendLine();
        report.AppendLine("Review the redacted output before sharing. Confidence scores apply only to Azure-detected");
        report.AppendLine("entities; they do not measure whether all sensitive information was found.");
        report.AppendLine("This report omits the redacted values but should still be treated as sensitive.");
        return report.ToString();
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
