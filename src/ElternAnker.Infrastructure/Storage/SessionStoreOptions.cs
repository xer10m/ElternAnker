namespace ElternAnker.Infrastructure.Storage;

public sealed class SessionStoreOptions
{
    public const string SectionName = "SessionStore";

    public const string StoragePathKey = $"{SectionName}:{nameof(StoragePath)}";

    public const string DefaultStoragePath = "data/sessions";

    public string StoragePath { get; set; } = DefaultStoragePath;
}
