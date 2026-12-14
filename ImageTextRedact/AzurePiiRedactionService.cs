using System.Text;
using System.Text.RegularExpressions;
using Azure;
using Azure.AI.TextAnalytics;
using Azure.Core;
using Azure.Identity;

internal sealed class AzurePiiRedactionService
{
    private const int MaximumRequestCharacters = 5000;
    private static readonly (Regex Pattern, string Replacement)[] SupplementalPatterns =
    [
        (new Regex(@"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", RegexOptions.IgnoreCase | RegexOptions.Compiled), "[REDACTED_EMAIL]"),
        (new Regex(@"\b\d{3}-\d{2}-\d{4}\b", RegexOptions.Compiled), "[REDACTED_SSN]"),
        (new Regex(@"\b(?:\d[ -]?){12,18}\d\b", RegexOptions.Compiled), "[REDACTED_PAYMENT_CARD]"),
        (new Regex(@"(?<!\w)(?:\+?1[ .-]?)?(?:\(?\d{3}\)?[ .-]?)\d{3}[ .-]\d{4}(?!\w)", RegexOptions.Compiled), "[REDACTED_PHONE]"),
        (new Regex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b", RegexOptions.Compiled), "[REDACTED_IP_ADDRESS]")
    ];

    private readonly TextAnalyticsClient client;

    public AzurePiiRedactionService(TextAnalyticsClient client)
    {
        this.client = client;
    }

    public static AzurePiiRedactionService Create(Uri endpoint, bool useManagedIdentity)
    {
        TokenCredential credential = useManagedIdentity
            ? new ManagedIdentityCredential(new ManagedIdentityCredentialOptions())
            : new DefaultAzureCredential(new DefaultAzureCredentialOptions
            {
                ExcludeManagedIdentityCredential = true
            });

        return new AzurePiiRedactionService(new TextAnalyticsClient(endpoint, credential));
    }

    public async Task<string> RedactAsync(string text, CancellationToken cancellationToken)
    {
        var redacted = new StringBuilder(text.Length);
        foreach (var chunk in ChunkText(text))
        {
            var response = await client.RecognizePiiEntitiesAsync(
                chunk,
                language: "en",
                cancellationToken: cancellationToken);
            redacted.Append(response.Value.RedactedText);
        }

        var result = redacted.ToString();
        foreach (var (pattern, replacement) in SupplementalPatterns)
        {
            result = pattern.Replace(result, replacement);
        }

        return result;
    }

    private static IEnumerable<string> ChunkText(string text)
    {
        for (var index = 0; index < text.Length; index += MaximumRequestCharacters)
        {
            yield return text.Substring(index, Math.Min(MaximumRequestCharacters, text.Length - index));
        }
    }
}
