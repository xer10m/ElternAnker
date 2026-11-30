using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Features.Sessions;
using ElternAnker.Api.Features.Sessions.GetStatus;
using ElternAnker.Infrastructure.Ai;
using Microsoft.AspNetCore.Hosting;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Sessions;

public sealed class GetStatusEndpointTests(ElternAnkerApiFactory factory)
    : IClassFixture<ElternAnkerApiFactory>
{
    private const string StatusUrl = $"{SessionsRoutes.Base}{SessionsRoutes.Status}";

    private readonly ElternAnkerApiFactory _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Get_Status_WithoutAiConfiguration_ReturnsOfflineFallbackMode()
    {
        // Act
        HttpResponseMessage response = await _client.GetAsync(StatusUrl);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        CoachingStatusResponse? status = await response.Content.ReadFromJsonAsync<CoachingStatusResponse>();
        status.ShouldNotBeNull();
        status.IsAiActive.ShouldBeFalse();
        status.ActiveModeLabel.ShouldBe(GetStatusHandler.FallbackModeLabel);
        status.ChatModel.ShouldBeNull();
    }

    [Fact]
    public async Task Get_Status_WithConfiguredLocalEndpoint_ReturnsAiActiveAndModelName()
    {
        // Arrange
        using var localAiFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting($"{AiOptions.SectionName}:{nameof(AiOptions.Endpoint)}", "http://localhost:11434/v1");
            builder.UseSetting($"{AiOptions.SectionName}:{nameof(AiOptions.ChatModel)}", "llama3.2");
            builder.UseSetting($"{AiOptions.SectionName}:{nameof(AiOptions.EmbeddingModel)}", "nomic-embed-text");
        });

        using HttpClient client = localAiFactory.CreateClient();

        // Act
        HttpResponseMessage response = await client.GetAsync(StatusUrl);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        CoachingStatusResponse? status = await response.Content.ReadFromJsonAsync<CoachingStatusResponse>();
        status.ShouldNotBeNull();
        status.IsAiActive.ShouldBeTrue();
        status.ActiveModeLabel.ShouldBe(GetStatusHandler.AiModeLabel);
        status.ChatModel.ShouldBe("llama3.2");
    }
}
