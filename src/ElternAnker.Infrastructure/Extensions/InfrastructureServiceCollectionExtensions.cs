using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Rag;
using ElternAnker.Infrastructure.StateMachine;
using ElternAnker.Infrastructure.Storage;
using ElternAnker.Infrastructure.VectorStore;
using Microsoft.Extensions.DependencyInjection;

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

        services.AddSingleton<IPedagogyVectorStore, FilePedagogyVectorStore>();
        services.AddSingleton<ISessionStore, InMemorySessionStore>();
        services.AddScoped<IRagEngine, StubRagEngine>();
        services.AddScoped<IDialogStateMachine, DialogStateMachine>();

        return services;
    }
}
