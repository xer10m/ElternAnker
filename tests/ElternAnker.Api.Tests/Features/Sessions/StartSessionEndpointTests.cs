using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Features.Sessions.StartSession;
using ElternAnker.Infrastructure.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Sessions;

public sealed class StartSessionEndpointTests(ElternAnkerApiFactory factory)
    : IClassFixture<ElternAnkerApiFactory>
{
    private const string StartUrl = "/api/sessions/start";
    private const string ProblemJsonMediaType = "application/problem+json";

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Post_StartSession_WithoutChildAge_UsesDefaultAgeAndCollectingContextState()
    {
        // Arrange
        StartSessionRequest request = new(ChildId: null);

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync(StartUrl, request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        StartSessionResponse? body = await response.Content.ReadFromJsonAsync<StartSessionResponse>();
        body.ShouldNotBeNull();
        body.SessionId.ShouldNotBe(Guid.Empty);
        body.ChildId.ShouldNotBe(Guid.Empty);
        body.ChildAgeYears.ShouldBe(ReflectionSession.DefaultChildAgeYears);
        body.State.ShouldBe(SessionState.CollectingContext);
        body.WelcomeMessage.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(18)]
    public async Task Post_StartSession_WithValidChildAge_ReturnsConfiguredAge(int childAgeYears)
    {
        // Arrange
        StartSessionRequest request = new(ChildId: null, ChildAgeYears: childAgeYears);

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync(StartUrl, request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        StartSessionResponse? body = await response.Content.ReadFromJsonAsync<StartSessionResponse>();
        body.ShouldNotBeNull();
        body.ChildAgeYears.ShouldBe(childAgeYears);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(19)]
    public async Task Post_StartSession_WithInvalidChildAge_ReturnsProblemDetails(int invalidAge)
    {
        // Arrange
        StartSessionRequest request = new(ChildId: null, ChildAgeYears: invalidAge);

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync(StartUrl, request);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ProblemJsonMediaType);

        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe(StatusCodes.Status400BadRequest);
    }
}
