using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Features.Sessions.Feedback;
using ElternAnker.Api.Features.Sessions.StartSession;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Sessions;

public sealed class FeedbackEndpointTests(ElternAnkerApiFactory factory)
    : IClassFixture<ElternAnkerApiFactory>
{
    private const string ProblemJsonMediaType = "application/problem+json";

    private readonly ElternAnkerApiFactory _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Post_Feedback_WithValidSession_ReturnsOkAndPersistsStructuredFeedback()
    {
        // Arrange
        HttpResponseMessage startResponse = await _client.PostAsJsonAsync("/api/sessions/start", new StartSessionRequest());
        StartSessionResponse? startBody = await startResponse.Content.ReadFromJsonAsync<StartSessionResponse>();
        startBody.ShouldNotBeNull();

        FeedbackRequest request = new(Rating: 5, Comment: "Der Impuls zum Zähneputzen hat mir sehr geholfen.");

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync($"/api/sessions/{startBody.SessionId}/feedback", request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        FeedbackResponse? body = await response.Content.ReadFromJsonAsync<FeedbackResponse>();
        body.ShouldNotBeNull();
        body.SessionId.ShouldBe(startBody.SessionId);
        body.Message.ShouldNotBeNullOrWhiteSpace();

        ISessionStore sessionStore = _factory.Services.GetRequiredService<ISessionStore>();
        sessionStore.ShouldBeOfType<FileSessionStore>();
        ReflectionSession? persisted = await sessionStore.GetSessionAsync(startBody.SessionId);
        persisted.ShouldNotBeNull();
        persisted.CurrentState.ShouldBe(SessionState.AwaitingFeedback);
        persisted.Feedback.ShouldNotBeNull();
        persisted.Feedback.Rating.ShouldBe(5);
        persisted.Feedback.Comment.ShouldBe("Der Impuls zum Zähneputzen hat mir sehr geholfen.");
        persisted.Feedback.SubmittedAtUtc.ShouldNotBe(default);
        persisted.ConversationHistory.ShouldNotContain(m => m.Role == ChatRoles.System);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public async Task Post_Feedback_WithInvalidRating_ReturnsBadRequestProblemDetails(int invalidRating)
    {
        // Arrange
        HttpResponseMessage startResponse = await _client.PostAsJsonAsync("/api/sessions/start", new StartSessionRequest());
        StartSessionResponse? startBody = await startResponse.Content.ReadFromJsonAsync<StartSessionResponse>();
        startBody.ShouldNotBeNull();

        FeedbackRequest request = new(Rating: invalidRating, Comment: "Ungültige Bewertung");

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync($"/api/sessions/{startBody.SessionId}/feedback", request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ProblemJsonMediaType);

        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe(StatusCodes.Status400BadRequest);
    }

    [Fact]
    public async Task Post_Feedback_WithUnknownSession_ReturnsNotFound()
    {
        // Arrange
        Guid unknownSessionId = Guid.NewGuid();
        FeedbackRequest request = new(Rating: 3, Comment: "Test");

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync($"/api/sessions/{unknownSessionId}/feedback", request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ProblemJsonMediaType);

        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe(StatusCodes.Status404NotFound);
    }
}
