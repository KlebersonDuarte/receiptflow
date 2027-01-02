namespace ReceiptFlow.LocalAccess;

public static class LocalEnvironment
{
    public static string RequireProcessorKey(Func<string, string?> read)
    {
        string[] deploymentMarkers = [
            "WEBSITE_SITE_NAME", "WEBSITE_INSTANCE_ID", "WEBSITE_HOSTNAME",
            "IDENTITY_ENDPOINT", "CONTAINER_APP_NAME", "KUBERNETES_SERVICE_HOST"
        ];
        var key = read("RF_PROCESSOR_KEY");
        if (read("RF_LOCAL") != "loopback-only" ||
            read("AZURE_FUNCTIONS_ENVIRONMENT") != "Development" ||
            deploymentMarkers.Any(name => !string.IsNullOrWhiteSpace(read(name))) ||
            key is not { Length: 64 } || !key.All(char.IsAsciiHexDigit))
        {
            throw new InvalidOperationException("Local access requires the isolated development profile.");
        }
        return key;
    }
}
