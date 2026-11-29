namespace ElternAnker.Infrastructure.Ai;

public sealed class AiOptions
{
    public const string SectionName = "Ai";

    public const string DefaultChatModel = "gpt-4o-mini";

    public const string DefaultEmbeddingModel = "text-embedding-3-small";

    public string? Endpoint { get; set; }

    public string? ApiKey { get; set; }

    public string ChatModel { get; set; } = DefaultChatModel;

    public string EmbeddingModel { get; set; } = DefaultEmbeddingModel;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    public static bool IsValid(AiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!string.IsNullOrWhiteSpace(options.Endpoint))
        {
            if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return false;
            }
        }

        if (options.IsConfigured &&
            (string.IsNullOrWhiteSpace(options.ChatModel) || string.IsNullOrWhiteSpace(options.EmbeddingModel)))
        {
            return false;
        }

        return true;
    }
}
