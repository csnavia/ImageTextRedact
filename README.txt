Azure AI Document Intelligence OCR and PII redaction console app
================================================================

Setup
-----
1. Create an Azure AI Document Intelligence resource and copy its endpoint.
   Set AzureDocumentIntelligence:Endpoint in ImageTextRedact\appsettings.json
   to that HTTPS endpoint. Do not store an API key in source control.

2. Sign in locally using an identity available to DefaultAzureCredential, such
   as Visual Studio or Azure CLI. Grant that identity the Cognitive Services
   User role on the Document Intelligence resource. For Azure hosting, enable
   managed identity, assign the role to it, and set UseManagedIdentity to true.

3. Configure folders under ImageProcessing:
   InputFolder     Folder containing files to list and process.
   OutputFolder    Separate folder where generated text files are written.
   OcrExtensions   Extensions sent to Document Intelligence, such as PDF and
                   image formats. Add extensions only when the Azure service
                   supports their file type; invalid service formats fail per file.
   TextExtensions  Extensions read directly as local UTF-8/Unicode text.
   CreateRedactionReport
                   true (default) writes a redaction report beside each
                   redacted file; false disables it. Invalid values are
                   treated as true.

   Extension values are case-insensitive; the leading dot is optional and is
   normalized. At least one list must be nonempty. The same extension cannot
   appear in both lists.

   Paths may be absolute or relative to the process working directory.
   Environment variables such as %USERPROFILE% are expanded on Windows.

4. Run with Visual Studio or, from the solution directory:
   dotnet run --project .\ImageTextRedact\ImageTextRedact.csproj

Environment overrides (PowerShell)
----------------------------------
$env:ImageProcessing__InputFolder = 'C:\path\to\input'
$env:ImageProcessing__OutputFolder = 'C:\path\to\output'
$env:ImageProcessing__OcrExtensions__0 = '.pdf'
$env:ImageProcessing__TextExtensions__0 = '.txt'
$env:AzureDocumentIntelligence__Endpoint = 'https://<resource>.cognitiveservices.azure.com/'
$env:AzureDocumentIntelligence__UseManagedIdentity = 'false'

Environment variables override appsettings.json. Environment variable names
use double underscores in place of JSON section separators.

Usage
-----
The app lists every top-level file in InputFolder and displays the total.
Subdirectories are not traversed.

Each supported file is processed separately. Prompts include the file's number
from the displayed list. Images and PDFs prompt for:
  E  Extract text only.
  R  Extract text and also create a PII-redacted copy.
  S  Skip the file without Azure requests or output.

Text files (.txt, .md, and .csv) prompt for:
  R  Create a redacted copy using Azure AI Language.
  S  Skip the file without output.

Files matching OcrExtensions are sent to the Azure AI Document Intelligence
prebuilt-read model. Files matching TextExtensions are read locally without an
OCR request or extracted-file copy. Other listed files are left unchanged. The
default OCR and text extension values are supplied in appsettings.json and can
be changed to match the formats accepted by your service version and local text
workflow.

For source image photo.jpg, the generated names are:
  photo.jpg_extracted.txt  Always written after a successful OCR request.
  photo.jpg_redacted.txt   Written only when R is selected.
  photo.jpg_redaction_report.txt
                           Written with the redacted file unless
                           CreateRedactionReport is false. Lists each
                           redaction's category, detection source (Azure or
                           pattern match), Azure confidence, and location.
                           It omits the redacted values.

For source text file letter.txt, choosing Y writes only:
  letter.txt_redacted.txt
  letter.txt_redaction_report.txt (unless disabled)

The original extension remains in the output name to prevent collisions between
files such as photo.jpg and photo.png. A re-run overwrites matching output files.

PII redaction uses Azure AI Language entity detection and replaces each match
with a readable marker containing its detected category, for example
[redacted_person], [redacted_date], or [redacted_organization]. Supplemental
patterns cover email addresses, US Social Security numbers, payment-card-like
digit sequences, US/Canada-style phone numbers, and IPv4 addresses. Azure AI
recognition is not a guarantee that every possible PII value was found; review
sensitive output before sharing it.

Azure errors, authentication failures, and local file errors are reported to
stderr with a nonzero exit code. Ctrl+C cancels the current operation. Source
images are never modified.

Reference
---------
https://learn.microsoft.com/azure/ai-services/document-intelligence/quickstarts/get-started-sdks-rest-api
