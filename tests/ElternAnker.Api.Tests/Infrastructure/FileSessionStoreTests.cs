using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Storage;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Infrastructure;

public sealed class FileSessionStoreTests : IDisposable
{
    private readonly string _testDirectory;

    public FileSessionStoreTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), "ElternAnkerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAndGetSessionAsync_PersistsFullSessionAcrossStoreRestarts()
    {
        // Arrange
        Guid sessionId = Guid.NewGuid();
        Guid childId = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        SessionFeedback feedback = new(5, "Sehr hilfreich für das Zähneputzen!", now);

        ReflectionSession original = new(
            SessionId: sessionId,
            ChildId: childId,
            CurrentState: SessionState.AwaitingFeedback,
            ConversationHistory:
            [
                new ChatMessage(ChatRoles.Assistant, "Willkommen!", now.AddMinutes(-2)),
                new ChatMessage(ChatRoles.User, "Heute war das Zähneputzen mit viel Fürsorge anstrengend.", now.AddMinutes(-1))
            ],
            SelectedImpulse: "Atme tief durch.",
            ChildAgeYears: 7)
        {
            RetrievedChunkIds = ["autonomiephase-anziehen", "ko-regulation-abend"],
            Feedback = feedback
        };

        using (FileSessionStore writerStore = new(_testDirectory))
        {
            // Act
            await writerStore.SaveSessionAsync(original);
        }

        // Assert - JSON file exists on disk with readable umlauts and survives store restart
        string expectedPath = Path.Combine(_testDirectory, $"{sessionId:D}.json");
        File.Exists(expectedPath).ShouldBeTrue();
        string persistedJson = await File.ReadAllTextAsync(expectedPath);
        persistedJson.ShouldContain("Zähneputzen");
        persistedJson.ShouldContain("Fürsorge");
        persistedJson.ShouldNotContain("\\u00E4", Case.Insensitive);
        persistedJson.ShouldNotContain("\\u00FC", Case.Insensitive);

        using FileSessionStore reloadedStore = new(_testDirectory);
        ReflectionSession? loaded = await reloadedStore.GetSessionAsync(sessionId);

        loaded.ShouldNotBeNull();
        loaded.SessionId.ShouldBe(sessionId);
        loaded.ChildId.ShouldBe(childId);
        loaded.CurrentState.ShouldBe(SessionState.AwaitingFeedback);
        loaded.ChildAgeYears.ShouldBe(7);
        loaded.SelectedImpulse.ShouldBe("Atme tief durch.");
        loaded.ConversationHistory.Count.ShouldBe(2);
        loaded.ConversationHistory[0].Role.ShouldBe(ChatRoles.Assistant);
        loaded.ConversationHistory[1].Content.ShouldBe("Heute war das Zähneputzen mit viel Fürsorge anstrengend.");
        loaded.RetrievedChunkIds.ShouldBe(["autonomiephase-anziehen", "ko-regulation-abend"]);
        loaded.Feedback.ShouldNotBeNull();
        loaded.Feedback.Rating.ShouldBe(5);
        loaded.Feedback.Comment.ShouldBe("Sehr hilfreich für das Zähneputzen!");
        loaded.Feedback.SubmittedAtUtc.ShouldBe(now);
    }

    [Theory]
    [InlineData("missing file", null)]
    [InlineData("corrupt json", "{ this is not valid json !!!")]
    [InlineData("mismatched sessionId", """{"sessionId":"00000000-0000-0000-0000-000000000001","childId":"00000000-0000-0000-0000-000000000002","currentState":"CollectingContext","conversationHistory":[]}""")]
    [InlineData("null conversationHistory", """{"sessionId":"{SESSION_ID}","childId":"00000000-0000-0000-0000-000000000002","currentState":"CollectingContext","conversationHistory":null}""")]
    public async Task GetSessionAsync_WithMissingCorruptOrInvalidFile_ReturnsNull(string scenario, string? rawContent)
    {
        // Arrange
        Guid sessionId = Guid.NewGuid();
        if (rawContent is not null)
        {
            string filePath = Path.Combine(_testDirectory, $"{sessionId:D}.json");
            await File.WriteAllTextAsync(filePath, rawContent.Replace("{SESSION_ID}", sessionId.ToString("D"), StringComparison.Ordinal));
        }

        using FileSessionStore store = new(_testDirectory);

        // Act
        ReflectionSession? loaded = await store.GetSessionAsync(sessionId);

        // Assert
        loaded.ShouldBeNull(scenario);
    }

    [Fact]
    public async Task SaveSessionAsync_OverwritesExistingSessionAtomicallyWithoutLeavingTempFiles()
    {
        // Arrange
        Guid sessionId = Guid.NewGuid();
        ReflectionSession initial = new(
            SessionId: sessionId,
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.CollectingContext,
            ConversationHistory: []);

        using FileSessionStore store = new(_testDirectory);
        await store.SaveSessionAsync(initial);

        ReflectionSession updated = initial with
        {
            CurrentState = SessionState.DeliveringImpulse,
            RetrievedChunkIds = ["chunk-a"]
        };

        // Act
        await store.SaveSessionAsync(updated);

        // Assert
        ReflectionSession? loaded = await store.GetSessionAsync(sessionId);
        loaded.ShouldNotBeNull();
        loaded.CurrentState.ShouldBe(SessionState.DeliveringImpulse);
        loaded.RetrievedChunkIds.ShouldBe(["chunk-a"]);
        Directory.GetFiles(_testDirectory, "*.tmp").ShouldBeEmpty();
    }
}
