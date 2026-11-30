namespace ElternAnker.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public const string DefaultChatModel = "gpt-4o-mini";

    public const string DefaultEmbeddingModel = "text-embedding-3-small";

    public const string LocalEndpointPlaceholderApiKey = "local";

    public const string TelemetrySourceName = "Experimental.Microsoft.Extensions.AI";

    public string? Endpoint { get; set; }

    public string? ApiKey { get; set; }

    public string ChatModel { get; set; } = DefaultChatModel;

    public string EmbeddingModel { get; set; } = DefaultEmbeddingModel;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) || HasValidHttpEndpoint(Endpoint);

    public string? ResolveApiKey()
    {
        if (!string.IsNullOrWhiteSpace(ApiKey))
        {
            return ApiKey;
        }

        return HasValidHttpEndpoint(Endpoint)
            ? LocalEndpointPlaceholderApiKey
            : null;
    }

    public static bool IsValid(AiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!string.IsNullOrWhiteSpace(options.Endpoint) && !HasValidHttpEndpoint(options.Endpoint))
        {
            return false;
        }

        if (options.IsConfigured &&
            (string.IsNullOrWhiteSpace(options.ChatModel) || string.IsNullOrWhiteSpace(options.EmbeddingModel)))
        {
            return false;
        }

        return true;
    }

    private static bool HasValidHttpEndpoint(string? endpoint) =>
        !string.IsNullOrWhiteSpace(endpoint) &&
        Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
