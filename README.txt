Azure Blob Storage console browser
==================================

Setup
-----
1. In ImageTextRedact\appsettings.json, set:
   AzureBlobStorage:ServiceUri = https://<account>.blob.core.windows.net
   AzureBlobStorage:ContainerName = <existing-container-name>
   Use the Blob service endpoint, not a portal URL, container URL, or SAS URL.
   Settings are copied to the build/publish output and loaded from that location.

2. Sign in to Azure in Visual Studio with an identity that has the
   Storage Blob Data Reader role on the container (or its storage account).
   Management roles such as Contributor alone do not grant blob data access.
   Allow time for new role assignments to propagate. Storage firewall/private
   endpoint rules must also allow this computer to reach the storage account.

   Local development uses developer credentials while excluding managed
   identity probing, which keeps console startup responsive. For Azure
   hosting, set AzureBlobStorage:UseManagedIdentity to true, enable a managed
   identity, and grant it the same data-reader role. No keys or connection
   strings are stored in the application. Do not put credentials in the JSON.

   If listing returns 403, assign Storage Blob Data Reader to the exact identity
   shown in Visual Studio and wait for RBAC propagation. The account's Owner,
   Contributor, or Storage Account Contributor roles do not grant blob reads.

3. Run with Visual Studio or, from the solution directory:
   dotnet run --project .\ImageTextRedact\ImageTextRedact.csproj

Environment overrides (PowerShell)
----------------------------------
$env:AzureBlobStorage__ServiceUri = 'https://<account>.blob.core.windows.net'
$env:AzureBlobStorage__ContainerName = '<existing-container-name>'
$env:AzureBlobStorage__UseManagedIdentity = 'false'

Environment variables override JSON settings. Supply both environment values
if appsettings.json is not present.

Usage
-----
Answer Y to load files; N, Enter, or end of input exits without contacting Azure.
The app counts all current blobs across all listing pages and displays the
first five in Azure's blob-name order (including any virtual-directory prefix).
Only those five names are retained in memory. Counting large containers can
require multiple requests. The list is a snapshot; concurrent changes can
cause a displayed file to become unavailable before it is selected.

Enter a displayed number to preview up to 1,000 decoded characters. You can
select more files from the same list, or enter Q to quit. Ctrl+C cancels Azure
operations. Invalid selections are prompted again; Azure/configuration/read
failures are reported to stderr with a nonzero exit code.

Previews are for text files: UTF-8 by default, with BOM detection for other
supported encodings. Characters are counted as .NET UTF-16 code units. Binary
files are not converted to text or processed with OCR. Preview reads use a
small streaming buffer instead of downloading the entire blob. Empty files
and empty containers are explicitly reported. This app never modifies blobs.

References
----------
https://learn.microsoft.com/en-us/azure/storage/blobs/storage-quickstart-blobs-dotnet
https://learn.microsoft.com/en-us/azure/storage/blobs/storage-blobs-list
https://learn.microsoft.com/en-us/azure/storage/blobs/storage-blob-download
https://learn.microsoft.com/en-us/dotnet/azure/sdk/authentication/credential-chains
