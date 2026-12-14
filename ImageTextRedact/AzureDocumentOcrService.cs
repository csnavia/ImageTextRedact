using Azure;
using Azure.AI.DocumentIntelligence;
using Azure.Core;
using Azure.Identity;

internal sealed class AzureDocumentOcrService
{
    private const string ReadModelId = "prebuilt-read";
    private readonly DocumentIntelligenceClient client;

    public AzureDocumentOcrService(DocumentIntelligenceClient client)
    {
        this.client = client;
    }

    public static AzureDocumentOcrService Create(Uri endpoint, bool useManagedIdentity)
    {
        var options = new DocumentIntelligenceClientOptions();
        options.Retry.Mode = RetryMode.Exponential;
        options.Retry.MaxRetries = 2;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(30);

        TokenCredential credential = useManagedIdentity
            ? new ManagedIdentityCredential(new ManagedIdentityCredentialOptions())
            : new DefaultAzureCredential(new DefaultAzureCredentialOptions
            {
                ExcludeManagedIdentityCredential = true
            });

        return new AzureDocumentOcrService(new DocumentIntelligenceClient(endpoint, credential, options));
    }

    public async Task<string> ExtractTextAsync(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(filePath);
        var operation = await client.AnalyzeDocumentAsync(
            WaitUntil.Completed,
            ReadModelId,
            BinaryData.FromStream(stream),
            cancellationToken);
        return operation.Value.Content;
    }
}
