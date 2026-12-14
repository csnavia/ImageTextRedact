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
            while (true)
            {
                Console.Write("Load the file list from Azure Blob Storage? [y/N]: ");
                var answer = Console.ReadLine()?.Trim();
                if (string.IsNullOrEmpty(answer) ||
                    answer.Equals("n", StringComparison.OrdinalIgnoreCase) ||
                    answer.Equals("no", StringComparison.OrdinalIgnoreCase))
                {
                    return 0;
                }

                if (answer.Equals("y", StringComparison.OrdinalIgnoreCase) ||
                    answer.Equals("yes", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                Console.WriteLine("Please enter Y or N.");
            }

            using var configuration = new ConfigurationManager();
            configuration.SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: true)
                .AddEnvironmentVariables();

            var serviceUri = configuration["AzureBlobStorage:ServiceUri"]?.Trim();
            var containerName = configuration["AzureBlobStorage:ContainerName"]?.Trim();
            var useManagedIdentity = bool.TryParse(
                configuration["AzureBlobStorage:UseManagedIdentity"],
                out var configuredUseManagedIdentity) && configuredUseManagedIdentity;
            if (!TryGetStorageEndpoint(serviceUri, out var endpoint) || string.IsNullOrWhiteSpace(containerName))
            {
                Console.Error.WriteLine(
                    "Configure AzureBlobStorage:ServiceUri with a valid endpoint such as " +
                    "https://<account>.blob.core.windows.net and AzureBlobStorage:ContainerName in " +
                    "appsettings.json, or set AzureBlobStorage__ServiceUri and " +
                    "AzureBlobStorage__ContainerName environment variables. The storage account name " +
                    "must be 3-24 lowercase letters or numbers and cannot contain underscores.");
                return 1;
            }

            var browser = BlobStorageBrowser.Create(endpoint, containerName, useManagedIdentity);
            await browser.BrowseAsync(cancellation.Token);
            return 0;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            Console.Error.WriteLine("Operation canceled.");
            return 130;
        }
        catch (TimeoutException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        catch (AuthenticationFailedException ex)
        {
            Console.Error.WriteLine(
                $"Azure sign-in failed: {ex.Message}\n" +
                "Sign in to Azure in Visual Studio (or enable UseManagedIdentity in Azure). Your identity needs the Storage Blob Data Reader role on the container.");
            return 1;
        }
        catch (RequestFailedException ex)
        {
            if (ex.Status == 403)
            {
                Console.Error.WriteLine(
                    "Azure denied access (403). The signed-in identity must have the Storage Blob Data Reader " +
                    "role on the storage account or container. A subscription Owner/Contributor role is not sufficient for blob data access.");
                return 1;
            }

            Console.Error.WriteLine($"Azure Blob Storage request failed ({ex.Status}, {ex.ErrorCode}).");
            Console.Error.WriteLine("Check the storage endpoint, container name, and network/firewall access.");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Unable to read configuration or file contents: {ex.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
        }
    }

    private static bool TryGetStorageEndpoint(string? serviceUri, out Uri endpoint)
    {
        endpoint = null!;
        if (!Uri.TryCreate(serviceUri, UriKind.Absolute, out var candidate) ||
            candidate.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(candidate.UserInfo) ||
            !string.IsNullOrEmpty(candidate.Query) ||
            !string.IsNullOrEmpty(candidate.Fragment) ||
            candidate.AbsolutePath != "/" ||
            !candidate.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var accountName = candidate.Host[..candidate.Host.IndexOf('.')];
        if (accountName.Length is < 3 or > 24 ||
            accountName.Any(character => character is not (>= 'a' and <= 'z' or >= '0' and <= '9')))
        {
            return false;
        }

        endpoint = candidate;
        return true;
    }
}
