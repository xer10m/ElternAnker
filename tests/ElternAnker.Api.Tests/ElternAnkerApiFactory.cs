using ElternAnker.Infrastructure.Storage;
using ElternAnker.Infrastructure.VectorStore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ElternAnker.Api.Tests;

/// <summary>
/// WebApplicationFactory that isolates chunk and session persistence in a temporary directory,
/// so integration tests never write into the real data/chunks or data/sessions folders.
/// </summary>
public sealed class ElternAnkerApiFactory : WebApplicationFactory<Program>
{
    private readonly string _storageRootDirectory =
        Path.Combine(Path.GetTempPath(), "ElternAnkerTests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting(VectorStoreOptions.StoragePathKey, Path.Combine(_storageRootDirectory, "chunks"));
        builder.UseSetting(SessionStoreOptions.StoragePathKey, Path.Combine(_storageRootDirectory, "sessions"));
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
