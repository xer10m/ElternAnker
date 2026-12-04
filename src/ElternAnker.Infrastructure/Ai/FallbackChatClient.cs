using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ElternAnker.Infrastructure.Ai;

/// <summary>
/// <see cref="DelegatingChatClient"/> middleware that retries once against a secondary
/// <see cref="IChatClient"/> when the primary client throws a transient/provider error or
/// returns an empty response, and ensures <see cref="ChatResponse.ModelId"/> is populated.
/// </summary>
public sealed partial class FallbackChatClient : DelegatingChatClient
{
    private readonly IChatClient _fallbackClient;
    private readonly ILogger<FallbackChatClient> _logger;
    private readonly string? _primaryModelName;
    private readonly string? _fallbackModelName;
    private readonly bool _disposeFallbackClient;

    public FallbackChatClient(
        IChatClient innerClient,
        IChatClient fallbackClient,
        ILogger<FallbackChatClient>? logger = null,
        string? primaryModelName = null,
        string? fallbackModelName = null,
        bool disposeFallbackClient = false)
        : base(innerClient)
    {
        ArgumentNullException.ThrowIfNull(fallbackClient);

        _fallbackClient = fallbackClient;
        _logger = logger ?? NullLogger<FallbackChatClient>.Instance;
        _primaryModelName = primaryModelName;
        _fallbackModelName = fallbackModelName;
        _disposeFallbackClient = disposeFallbackClient;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> materializedMessages = messages as IReadOnlyList<ChatMessage> ?? messages.ToList();

        try
        {
            ChatResponse primaryResponse = await base.GetResponseAsync(materializedMessages, options, cancellationToken);
            if (!string.IsNullOrWhiteSpace(primaryResponse.Text))
            {
                primaryResponse.ModelId ??= ResolveModelId(InnerClient, _primaryModelName);
                return primaryResponse;
            }

            LogEmptyPrimaryResponse(
                ResolveModelId(InnerClient, _primaryModelName) ?? "primary",
                ResolveModelId(_fallbackClient, _fallbackModelName) ?? "fallback");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogPrimaryFailed(
                ResolveModelId(InnerClient, _primaryModelName) ?? "primary",
                ResolveModelId(_fallbackClient, _fallbackModelName) ?? "fallback",
                ex);
        }

        ChatResponse fallbackResponse = await _fallbackClient.GetResponseAsync(materializedMessages, options, cancellationToken);
        fallbackResponse.ModelId ??= ResolveModelId(_fallbackClient, _fallbackModelName);
        return fallbackResponse;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _disposeFallbackClient)
        {
            _fallbackClient.Dispose();
        }

        base.Dispose(disposing);
    }

    internal static string? ResolveModelId(IChatClient client, string? configuredModelName) =>
        client.GetService<ChatClientMetadata>()?.DefaultModelId ?? configuredModelName;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Primary AI chat model '{PrimaryModel}' failed; retrying once with fallback model '{FallbackModel}'.")]
    private partial void LogPrimaryFailed(string primaryModel, string fallbackModel, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Primary AI chat model '{PrimaryModel}' returned an empty response; retrying once with fallback model '{FallbackModel}'.")]
    private partial void LogEmptyPrimaryResponse(string primaryModel, string fallbackModel);
}

public static class FallbackChatClientBuilderExtensions
{
    public static ChatClientBuilder UseFallback(
        this ChatClientBuilder builder,
        IChatClient fallbackClient,
        ILogger<FallbackChatClient>? logger = null,
        string? primaryModelName = null,
        string? fallbackModelName = null,
        bool disposeFallbackClient = false)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(fallbackClient);

        return builder.Use(innerClient => new FallbackChatClient(
            innerClient,
            fallbackClient,
            logger,
            primaryModelName,
            fallbackModelName,
            disposeFallbackClient));
    }
}
