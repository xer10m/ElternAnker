using ElternAnker.Infrastructure.VectorStore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ElternAnker.Api.Tests;

/// <summary>
/// WebApplicationFactory that isolates chunk persistence in a temporary directory,
/// so integration tests never write into the real data/chunks folder.
/// </summary>
public sealed class ElternAnkerApiFactory : WebApplicationFactory<Program>
{
    private readonly string _storageDirectory =
        Path.Combine(Path.GetTempPath(), "ElternAnkerTests", Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting(VectorStoreOptions.StoragePathKey, _storageDirectory);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && Directory.Exists(_storageDirectory))
        {
            Directory.Delete(_storageDirectory, recursive: true);
        }
    }
}
