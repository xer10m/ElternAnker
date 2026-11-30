using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ElternAnker.Infrastructure.Storage;

public sealed partial class FileSessionStore : ISessionStore, IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement)
    };

    private readonly string _storageDirectory;
    private readonly string _storageDirectoryWithSeparator;
    private readonly ILogger<FileSessionStore> _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    [ActivatorUtilitiesConstructor]
    public FileSessionStore(
        IOptions<SessionStoreOptions> options,
        IHostEnvironment environment,
        ILogger<FileSessionStore> logger)
        : this(ResolveStorageDirectory(options, environment), logger)
    {
    }

    public FileSessionStore(string storageDirectory, ILogger<FileSessionStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageDirectory);

        _storageDirectory = Path.GetFullPath(storageDirectory);
        _storageDirectoryWithSeparator = _storageDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _storageDirectory
            : _storageDirectory + Path.DirectorySeparatorChar;
        _logger = logger ?? NullLogger<FileSessionStore>.Instance;

        Directory.CreateDirectory(_storageDirectory);
    }

    public async Task<ReflectionSession?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default)
    {
        string filePath = ResolveSessionFilePath(sessionId);

        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            string json = await File.ReadAllTextAsync(filePath, cancellationToken);
            ReflectionSession? session = JsonSerializer.Deserialize<ReflectionSession>(json, _jsonOptions);
            if (session is null || session.SessionId != sessionId || session.ConversationHistory is null)
            {
                LogInvalidSessionFile(filePath);
                return null;
            }

            return session.RetrievedChunkIds is null
                ? session with { RetrievedChunkIds = [] }
                : session;
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            LogMalformedSessionFile(filePath, ex);
            return null;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveSessionAsync(ReflectionSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        string filePath = ResolveSessionFilePath(session.SessionId);
        string json = JsonSerializer.Serialize(session, _jsonOptions);
        string tempFilePath = Path.Combine(
            _storageDirectory,
            string.Create(CultureInfo.InvariantCulture, $".{Guid.NewGuid():N}.tmp"));

        await _ioLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_storageDirectory);
            await File.WriteAllTextAsync(tempFilePath, json, cancellationToken);
            File.Move(tempFilePath, filePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempFilePath))
            {
                File.Delete(tempFilePath);
            }

            throw;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public void Dispose() => _ioLock.Dispose();

    private string ResolveSessionFilePath(Guid sessionId)
    {
        string fileName = string.Create(CultureInfo.InvariantCulture, $"{sessionId:D}.json");
        string filePath = Path.GetFullPath(fileName, _storageDirectory);
        if (!filePath.StartsWith(_storageDirectoryWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Session ID resolves outside the configured storage directory.", nameof(sessionId));
        }

        return filePath;
    }

    private static string ResolveStorageDirectory(IOptions<SessionStoreOptions> options, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);

        string configuredPath = options.Value.StoragePath;
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            configuredPath = SessionStoreOptions.DefaultStoragePath;
        }

        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(environment.ContentRootPath, configuredPath);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping malformed session file '{FilePath}'.")]
    private partial void LogMalformedSessionFile(string filePath, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping invalid session file '{FilePath}' because its payload is incomplete or mismatched.")]
    private partial void LogInvalidSessionFile(string filePath);
}
