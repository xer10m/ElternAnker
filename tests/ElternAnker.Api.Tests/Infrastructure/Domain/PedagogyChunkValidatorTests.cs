using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Domain;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Infrastructure.Domain;

public sealed class PedagogyChunkValidatorTests
{
    private static readonly PedagogyChunk _valid = TestChunks.Create("gueltiger-chunk-01", "Gültiger Chunk");

    [Fact]
    public void Validate_ValidChunk_ReturnsNoErrors() =>
        PedagogyChunkValidator.Validate(_valid).ShouldBeEmpty();

    public static TheoryData<string, PedagogyChunk> InvalidChunks => new()
    {
        { "empty id", _valid with { Id = " " } },
        { "id not a slug", _valid with { Id = "Kein Slug!" } },
        { "id with path traversal", _valid with { Id = "../escape" } },
        { "undefined domain", _valid with { Domain = (ChunkDomain)42 } },
        { "empty topic", _valid with { Topic = "" } },
        { "negative min age", _valid with { MinAgeYears = -1 } },
        { "max age above 18", _valid with { MaxAgeYears = 19 } },
        { "min age above max age", _valid with { MinAgeYears = 8, MaxAgeYears = 4 } },
        { "empty tags", _valid with { Tags = [] } },
        { "blank tag entry", _valid with { Tags = ["ok", " "] } },
        { "empty situation triggers", _valid with { SituationTriggers = [] } },
        { "empty core concept", _valid with { CoreConcept = "" } },
        { "empty reframing perspective", _valid with { ReframingPerspective = " " } },
        { "empty actionable ideas", _valid with { ActionableIdeas = [] } },
        { "empty reflection question", _valid with { ReflectionQuestion = "" } },
        { "missing list (null from JSON)", _valid with { Tags = null! } },
    };

    [Theory]
    [MemberData(nameof(InvalidChunks))]
    public void Validate_InvalidChunk_ReturnsErrors(string scenario, PedagogyChunk chunk)
    {
        IReadOnlyList<string> errors = PedagogyChunkValidator.Validate(chunk);

        errors.ShouldNotBeEmpty(scenario);
    }
}
