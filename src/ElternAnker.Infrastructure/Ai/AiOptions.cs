namespace ElternAnker.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public const string DefaultGeminiEndpoint = "https://generativelanguage.googleapis.com/v1beta/openai/";

    public const string DefaultChatModel = "gemini-4-hydrogen";

    public const string DefaultFallbackChatModel = "gemini-2.5-flash";

    public const string DefaultEmbeddingModel = "gemini-embedding-2";

    public const int DefaultMaxRetries = 1;

    public const int DefaultNetworkTimeoutSeconds = 25;

    public const string LocalEndpointPlaceholderApiKey = "local";

    public const string TelemetrySourceName = "Experimental.Microsoft.Extensions.AI";

    public string? Endpoint { get; set; }

    public string? ApiKey { get; set; }

    public string ChatModel { get; set; } = DefaultChatModel;

    public string? FallbackChatModel { get; set; } = DefaultFallbackChatModel;

    public string EmbeddingModel { get; set; } = DefaultEmbeddingModel;

    public int MaxRetries { get; set; } = DefaultMaxRetries;

    public int NetworkTimeoutSeconds { get; set; } = DefaultNetworkTimeoutSeconds;

    public bool HasDistinctFallbackChatModel =>
        !string.IsNullOrWhiteSpace(FallbackChatModel) &&
        !string.Equals(FallbackChatModel.Trim(), ChatModel.Trim(), StringComparison.OrdinalIgnoreCase);

    public string ResolveChatModel() => ChatModel.Trim();

    public string? ResolveFallbackChatModel() =>
        HasDistinctFallbackChatModel ? FallbackChatModel!.Trim() : null;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ApiKey) || HasLoopbackHttpEndpoint(Endpoint);

    public string? ResolveApiKey()
    {
        if (!string.IsNullOrWhiteSpace(ApiKey))
        {
            return ApiKey;
        }

        return HasLoopbackHttpEndpoint(Endpoint)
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

        if (options.MaxRetries < 0 || options.NetworkTimeoutSeconds <= 0)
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

    private static bool HasLoopbackHttpEndpoint(string? endpoint) =>
        !string.IsNullOrWhiteSpace(endpoint) &&
        Uri.TryCreate(endpoint, UriKind.Absolute, out Uri? uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
        uri.IsLoopback;
}
