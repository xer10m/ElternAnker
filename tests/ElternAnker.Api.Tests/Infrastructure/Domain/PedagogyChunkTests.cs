using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Domain;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Infrastructure.Domain;

public sealed class PedagogyChunkTests
{
    private static readonly PedagogyChunk _chunk = TestChunks.Create(
        id: "klassenclown-humor",
        topic: "Humor als Bindungsangebot",
        minAgeYears: 6,
        maxAgeYears: 10,
        tags: ["humor", "klassenclown"],
        situationTriggers: ["Mein Kind bringt im Unterricht alle zum Lachen."],
        coreConcept: "Humor stiftet Zugehörigkeit.",
        reframingPerspective: "Der Humor deines Kindes ist eine Ressource.",
        actionableIdeas: ["Würdige den Witz zuerst."],
        reflectionQuestion: "Welches Bedürfnis steckt dahinter?");

    [Fact]
    public void BuildSearchText_CombinesRetrievalFieldsOnly()
    {
        // Act
        string searchText = _chunk.BuildSearchText();

        // Assert
        searchText.ShouldContain("Humor als Bindungsangebot");
        searchText.ShouldContain("humor");
        searchText.ShouldContain("klassenclown");
        searchText.ShouldContain("Mein Kind bringt im Unterricht alle zum Lachen.");
        searchText.ShouldContain("Humor stiftet Zugehörigkeit.");

        searchText.ShouldNotContain(_chunk.ReframingPerspective);
        searchText.ShouldNotContain(_chunk.ActionableIdeas[0]);
        searchText.ShouldNotContain(_chunk.ReflectionQuestion);
    }

    [Fact]
    public void ToCoachingContext_ContainsOnlyCoachingFields()
    {
        // Act
        ChunkCoachingContext context = _chunk.ToCoachingContext();

        // Assert
        context.CoreConcept.ShouldBe(_chunk.CoreConcept);
        context.ReframingPerspective.ShouldBe(_chunk.ReframingPerspective);
        context.ActionableIdeas.ShouldBe(_chunk.ActionableIdeas);
        context.ReflectionQuestion.ShouldBe(_chunk.ReflectionQuestion);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    [InlineData(8, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void CoversAge_ChecksInclusiveNumericRange(int ageYears, bool expected) =>
        _chunk.CoversAge(ageYears).ShouldBe(expected);

    [Fact]
    public void ComputeContentHash_IgnoresIdButReflectsContent()
    {
        // Arrange
        PedagogyChunk sameContentOtherId = _chunk with { Id = "anderer-slug" };
        PedagogyChunk otherContent = _chunk with { CoreConcept = "Ein ganz anderes Konzept." };
        PedagogyChunk equalListsNewInstances = _chunk with { Tags = ["humor", "klassenclown"] };

        // Act & Assert
        sameContentOtherId.ComputeContentHash().ShouldBe(_chunk.ComputeContentHash());
        equalListsNewInstances.ComputeContentHash().ShouldBe(_chunk.ComputeContentHash());
        otherContent.ComputeContentHash().ShouldNotBe(_chunk.ComputeContentHash());
    }
}
