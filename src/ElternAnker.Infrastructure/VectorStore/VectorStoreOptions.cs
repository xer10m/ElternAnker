namespace ElternAnker.Infrastructure.VectorStore;

public sealed class VectorStoreOptions
{
    public const string SectionName = "VectorStore";

    public const string StoragePathKey = $"{SectionName}:{nameof(StoragePath)}";

    public const string DefaultStoragePath = "data/chunks";

    public string StoragePath { get; set; } = DefaultStoragePath;
}
