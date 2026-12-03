using ElternAnker.Infrastructure.Ai;
using ElternAnker.Infrastructure.Storage;
using ElternAnker.Infrastructure.VectorStore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ElternAnker.Api.Tests;

/// <summary>
/// WebApplicationFactory that isolates chunk/session persistence and clears local developer AI secrets,
/// so integration tests stay 100% deterministic offline and never write into real data folders.
/// </summary>
public sealed class ElternAnkerApiFactory : WebApplicationFactory<Program>
{
    private readonly string _storageRootDirectory =
        Path.Combine(Path.GetTempPath(), "ElternAnkerTests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting(VectorStoreOptions.StoragePathKey, Path.Combine(_storageRootDirectory, "chunks"));
        builder.UseSetting(SessionStoreOptions.StoragePathKey, Path.Combine(_storageRootDirectory, "sessions"));
        builder.UseSetting($"{AiOptions.SectionName}:{nameof(AiOptions.Endpoint)}", string.Empty);
        builder.UseSetting($"{AiOptions.SectionName}:{nameof(AiOptions.ApiKey)}", string.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && Directory.Exists(_storageRootDirectory))
        {
            Directory.Delete(_storageRootDirectory, recursive: true);
        }
    }
}
