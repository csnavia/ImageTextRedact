using Azure;
using Azure.Identity;
using Microsoft.Extensions.Configuration;

internal static class Program
{
    public static async Task<int> Main()
    {
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, args) =>
        {
            args.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            using var configuration = new ConfigurationManager();
            configuration.SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false)
                .AddEnvironmentVariables();

            var inputFolder = ResolvePath(configuration["ImageProcessing:InputFolder"]);
            var outputFolder = ResolvePath(configuration["ImageProcessing:OutputFolder"]);
            var ocrExtensions = configuration.GetSection("ImageProcessing:OcrExtensions")
                .GetChildren()
                .Select(section => section.Value)
                .OfType<string>();
            var textExtensions = configuration.GetSection("ImageProcessing:TextExtensions")
                .GetChildren()
                .Select(section => section.Value)
                .OfType<string>();
            var endpointText = configuration["AzureDocumentIntelligence:Endpoint"]?.Trim();
            var useManagedIdentity = bool.TryParse(
                configuration["AzureDocumentIntelligence:UseManagedIdentity"],
                out var configuredUseManagedIdentity) && configuredUseManagedIdentity;
            ValidateConfiguration(inputFolder, outputFolder, endpointText, out var endpoint);
            var createRedactionReport = !bool.TryParse(
                configuration["ImageProcessing:CreateRedactionReport"],
                out var configuredCreateReport) || configuredCreateReport;

            if (PathsReferToSameDirectory(inputFolder!, outputFolder!))
            {
                throw new ArgumentException("InputFolder and OutputFolder must be different directories.");
            }

            var ocrService = AzureDocumentOcrService.Create(endpoint, useManagedIdentity);
            var piiRedactionService = AzurePiiRedactionService.Create(endpoint, useManagedIdentity);
            var processor = new ImageFileProcessor(
                inputFolder!,
                outputFolder!,
                ocrExtensions,
                textExtensions,
                ocrService,
                piiRedactionService,
                createRedactionReport);
            var files = processor.GetFiles();
            Console.WriteLine($"Total files in input folder: {files.Count}");
            if (files.Count == 0)
            {
                Console.WriteLine("No files were found.");
                return 0;
            }

            for (var index = 0; index < files.Count; index++)
            {
                Console.WriteLine($"{index + 1}. {Path.GetFileName(files[index])}");
            }

            var processableFiles = files
                .Select((path, index) => new { Path = path, Number = index + 1 })
                .Where(file => processor.IsProcessable(file.Path))
                .ToList();
            Console.WriteLine($"Files available for processing: {processableFiles.Count}");
            if (processableFiles.Count == 0)
            {
                Console.WriteLine(
                    $"No supported files were found. Configured extensions: {processor.SupportedExtensions}.");
                return 0;
            }

            foreach (var file in processableFiles)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var fileName = Path.GetFileName(file.Path);
                var choice = processor.IsTextFile(file.Path)
                    ? PromptForTextRedaction(file.Number, fileName)
                    : PromptForImageProcessing(file.Number, fileName);
                if (choice == ProcessingChoice.Skip)
                {
                    Console.WriteLine($"Skipped: {fileName}");
                    continue;
                }

                await processor.ProcessAsync(
                    file.Path,
                    redactPii: choice == ProcessingChoice.Redact,
                    cancellationToken: cancellation.Token);
            }

            return 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Operation canceled.");
            return 130;
        }
        catch (AuthenticationFailedException ex)
        {
            Console.Error.WriteLine($"Azure sign-in failed: {ex.Message}");
            Console.Error.WriteLine("Sign in through Visual Studio or Azure CLI. The identity needs Cognitive Services User access to the Document Intelligence resource.");
            return 1;
        }
        catch (RequestFailedException ex)
        {
            Console.Error.WriteLine($"Azure AI Document Intelligence request failed ({ex.Status}, {ex.ErrorCode}).");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Image processing failed: {ex.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static ProcessingChoice PromptForImageProcessing(int fileNumber, string fileName)
    {
        while (true)
        {
            Console.Write($"{fileNumber}. {fileName}: [E]xtract, [R]edact, or [S]kip? ");
            var answer = ReadSelection();
            if (answer.Equals("e", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("extract", StringComparison.OrdinalIgnoreCase))
            {
                return ProcessingChoice.Extract;
            }

            if (answer.Equals("r", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("redact", StringComparison.OrdinalIgnoreCase))
            {
                return ProcessingChoice.Redact;
            }

            if (answer.Equals("s", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("skip", StringComparison.OrdinalIgnoreCase))
            {
                return ProcessingChoice.Skip;
            }

            Console.WriteLine("Please enter E, R, or S.");
        }
    }

    private static ProcessingChoice PromptForTextRedaction(int fileNumber, string fileName)
    {
        while (true)
        {
            Console.Write($"{fileNumber}. {fileName}: [R]edact or [S]kip? ");
            var answer = ReadSelection();
            if (answer.Equals("r", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("redact", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("yes", StringComparison.OrdinalIgnoreCase))
            {
                return ProcessingChoice.Redact;
            }

            if (answer.Equals("s", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("skip", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("n", StringComparison.OrdinalIgnoreCase) ||
                answer.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                return ProcessingChoice.Skip;
            }

            Console.WriteLine("Please enter R or S.");
        }
    }

    private enum ProcessingChoice
    {
        Extract,
        Redact,
        Skip
    }

    private static string ReadSelection()
    {
        var answer = Console.ReadLine()?.Trim();
        return answer ?? throw new EndOfStreamException("No selection was entered before standard input closed.");
    }

    private static string? ResolvePath(string? configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return null;
        }

        var expandedPath = Environment.ExpandEnvironmentVariables(configuredPath.Trim());
        return Path.GetFullPath(expandedPath, Environment.CurrentDirectory);
    }

    private static void ValidateConfiguration(
        string? inputFolder,
        string? outputFolder,
        string? endpointText,
        out Uri endpoint)
    {
        if (inputFolder is null || outputFolder is null)
        {
            throw new ArgumentException(
                "Configure ImageProcessing:InputFolder and ImageProcessing:OutputFolder in appsettings.json.");
        }

        if (!Uri.TryCreate(endpointText, UriKind.Absolute, out endpoint!) ||
            endpoint.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(endpoint.UserInfo))
        {
            throw new ArgumentException(
                "Configure AzureDocumentIntelligence:Endpoint with the HTTPS endpoint from your Azure AI resource.");
        }

        if (!Directory.Exists(inputFolder))
        {
            throw new DirectoryNotFoundException($"Input folder was not found: {inputFolder}");
        }
    }

    private static bool PathsReferToSameDirectory(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(left),
            Path.TrimEndingDirectorySeparator(right),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
