using System.ClientModel;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Ai;
using ElternAnker.Infrastructure.Rag;
using ElternAnker.Infrastructure.StateMachine;
using ElternAnker.Infrastructure.Storage;
using ElternAnker.Infrastructure.VectorStore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;

namespace ElternAnker.Infrastructure.Extensions;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        services.AddOptions<VectorStoreOptions>()
            .BindConfiguration(VectorStoreOptions.SectionName)
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.StoragePath),
                $"{VectorStoreOptions.StoragePathKey} must not be empty.")
            .ValidateOnStart();

        services.AddOptions<SessionStoreOptions>()
            .BindConfiguration(SessionStoreOptions.SectionName)
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.StoragePath),
                $"{SessionStoreOptions.StoragePathKey} must not be empty.")
            .ValidateOnStart();

        services.AddOptions<AiOptions>()
            .BindConfiguration(AiOptions.SectionName)
            .Validate(
                AiOptions.IsValid,
                $"{AiOptions.SectionName} configuration is invalid (Endpoint must be an absolute HTTP(S) URI, and ChatModel/EmbeddingModel are required when ApiKey or Endpoint is set).")
            .ValidateOnStart();

        services.AddSingleton<ConfiguredAiClients>();

        services.AddSingleton<IPedagogyVectorStore>(sp =>
        {
            IEmbeddingGenerator<string, Embedding<float>>? embeddingGenerator =
                sp.GetService<IEmbeddingGenerator<string, Embedding<float>>>()
                ?? sp.GetRequiredService<ConfiguredAiClients>().EmbeddingGenerator;

            return new FilePedagogyVectorStore(
                sp.GetRequiredService<IOptions<VectorStoreOptions>>(),
                sp.GetRequiredService<IHostEnvironment>(),
                sp.GetRequiredService<ILogger<FilePedagogyVectorStore>>(),
                embeddingGenerator);
        });

        services.AddSingleton<ISessionStore, FileSessionStore>();

        services.AddScoped<IRagEngine>(sp =>
        {
            IChatClient? chatClient =
                sp.GetService<IChatClient>()
                ?? sp.GetRequiredService<ConfiguredAiClients>().ChatClient;

            return chatClient is not null
                ? new AiRagEngine(chatClient, sp.GetRequiredService<ILogger<AiRagEngine>>())
                : new StubRagEngine();
        });

        services.AddScoped<IDialogStateMachine, DialogStateMachine>();

        return services;
    }

    private sealed class ConfiguredAiClients : IDisposable
    {
        public ConfiguredAiClients(IOptions<AiOptions> options, ILoggerFactory loggerFactory)
        {
            AiOptions value = options.Value;
            string? resolvedApiKey = value.ResolveApiKey();
            if (!value.IsConfigured || string.IsNullOrWhiteSpace(resolvedApiKey))
            {
                return;
            }

            ApiKeyCredential credential = new(resolvedApiKey);
            OpenAIClient openAiClient = string.IsNullOrWhiteSpace(value.Endpoint)
                ? new OpenAIClient(credential)
                : new OpenAIClient(credential, new OpenAIClientOptions
                {
                    Endpoint = new Uri(value.Endpoint, UriKind.Absolute)
                });

            ChatClient = openAiClient
                .GetChatClient(value.ChatModel)
                .AsIChatClient()
                .AsBuilder()
                .UseOpenTelemetry(loggerFactory, sourceName: AiOptions.TelemetrySourceName)
                .Build();

            EmbeddingGenerator = openAiClient
                .GetEmbeddingClient(value.EmbeddingModel)
                .AsIEmbeddingGenerator()
                .AsBuilder()
                .UseOpenTelemetry(loggerFactory, sourceName: AiOptions.TelemetrySourceName)
                .Build();
        }

        public IChatClient? ChatClient { get; }

        public IEmbeddingGenerator<string, Embedding<float>>? EmbeddingGenerator { get; }

        public void Dispose()
        {
            ChatClient?.Dispose();
            EmbeddingGenerator?.Dispose();
        }
    }
}
