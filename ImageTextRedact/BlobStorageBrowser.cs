using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

internal sealed class BlobStorageBrowser
{
    private const int DisplayedFileCount = 5;
    private const int PreviewCharacterCount = 1000;
    private readonly BlobContainerClient container;

    public BlobStorageBrowser(BlobContainerClient container)
    {
        this.container = container;
    }

    public static BlobStorageBrowser Create(Uri serviceUri, string containerName, bool useManagedIdentity)
    {
        var options = new BlobClientOptions();
        options.Retry.Mode = RetryMode.Exponential;
        options.Retry.MaxRetries = 1;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(10);

        TokenCredential credential = useManagedIdentity
            ? new ManagedIdentityCredential(new ManagedIdentityCredentialOptions())
            : new DefaultAzureCredential(new DefaultAzureCredentialOptions
            {
                ExcludeManagedIdentityCredential = true
            });
        var service = new BlobServiceClient(serviceUri, credential, options);
        return new BlobStorageBrowser(service.GetBlobContainerClient(containerName));
    }

    public async Task BrowseAsync(CancellationToken cancellationToken)
    {
        Console.WriteLine("Connecting to Azure Blob Storage (authentication and listing can take up to 20 seconds)...");
        var files = new List<string>(DisplayedFileCount);
        long total = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var listingCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeout.Token);

        try
        {
            await foreach (var page in container.GetBlobsAsync(cancellationToken: listingCancellation.Token)
                               .AsPages(pageSizeHint: 5000)
                               .WithCancellation(listingCancellation.Token))
            {
                foreach (var blob in page.Values)
                {
                    total++;
                    if (files.Count < DisplayedFileCount)
                    {
                        files.Add(blob.Name);
                    }
                }

                Console.WriteLine($"Counted {total} file(s) so far...");
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException(
                "The Blob Storage listing did not complete within 20 seconds. Verify network access, " +
                "the storage firewall/private endpoint, and that your Azure identity has Storage Blob Data Reader access.");
        }

        Console.WriteLine($"Total files: {total}");
        if (files.Count == 0)
        {
            Console.WriteLine("The container is empty.");
            return;
        }

        Console.WriteLine($"First {files.Count} files:");
        for (var index = 0; index < files.Count; index++)
        {
            Console.WriteLine($"{index + 1}. {files[index]}");
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Console.Write($"Select a file (1-{files.Count}) to preview, or Q to quit: ");
            var input = Console.ReadLine()?.Trim();
            if (input is null || input.Equals("q", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!int.TryParse(input, out var selection) || selection < 1 || selection > files.Count)
            {
                Console.WriteLine($"Please enter a number from 1 to {files.Count}, or Q to quit.");
                continue;
            }

            await PreviewAsync(files[selection - 1], cancellationToken);
        }
    }

    private async Task PreviewAsync(string name, CancellationToken cancellationToken)
    {
        await using var stream = await container.GetBlobClient(name).OpenReadAsync(
            new BlobOpenReadOptions(allowModifications: false) { BufferSize = 4096 },
            cancellationToken);
        using var reader = new StreamReader(stream);
        var buffer = new char[PreviewCharacterCount];
        var length = await reader.ReadBlockAsync(buffer.AsMemory(), cancellationToken);
        Console.WriteLine($"--- {name}: first {length} characters (maximum {PreviewCharacterCount}) ---");
        Console.WriteLine(length == 0 ? "(File is empty.)" : new string(buffer, 0, length));
        Console.WriteLine("--- End of preview ---");
    }
}
