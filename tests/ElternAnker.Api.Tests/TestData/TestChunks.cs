using ElternAnker.Infrastructure.Domain;

namespace ElternAnker.Api.Tests.TestData;

/// <summary>
/// Builds valid v2 <see cref="PedagogyChunk"/> instances for tests with sensible defaults,
/// so each test only spells out the fields that matter for its scenario.
/// </summary>
internal static class TestChunks
{
    public static PedagogyChunk Create(
        string id,
        string topic,
        int minAgeYears = 2,
        int maxAgeYears = 6,
        IReadOnlyList<string>? tags = null,
        IReadOnlyList<string>? situationTriggers = null,
        string? coreConcept = null,
        string? reframingPerspective = null,
        IReadOnlyList<string>? actionableIdeas = null,
        string? reflectionQuestion = null) =>
        new(
            Id: id,
            Domain: ChunkDomain.Child,
            Topic: topic,
            MinAgeYears: minAgeYears,
            MaxAgeYears: maxAgeYears,
            Tags: tags ?? [$"{id}-tag"],
            SituationTriggers: situationTriggers ?? [$"Trigger für {topic}."],
            CoreConcept: coreConcept ?? $"Kernkonzept zu {topic}.",
            ReframingPerspective: reframingPerspective ?? $"Perspektive zu {topic}.",
            ActionableIdeas: actionableIdeas ?? [$"Impuls zu {topic}."],
            ReflectionQuestion: reflectionQuestion ?? $"Was bedeutet {topic} für dich?");

    /// <summary>Toothbrushing chunk for toddlers – a typical distractor for non-hygiene scenarios.</summary>
    public static PedagogyChunk ToothbrushingDistractor(string id = "distraktor-zaehneputzen") =>
        Create(
            id,
            topic: "Zähneputzen ohne Machtkampf",
            minAgeYears: 2,
            maxAgeYears: 5,
            tags: ["zähneputzen", "hygiene", "zahnbürste"],
            situationTriggers: ["Beim Zähneputzen presst mein Kind den Mund fest zusammen."],
            coreConcept: "Körpernahe Pflege-Routinen lösen Widerstand aus, wenn Kontrolle fehlt.",
            reframingPerspective: "DISTRAKTOR-ZAEHNE: Widerstand beim Putzen ist kein Trotz gegen dich.",
            actionableIdeas: ["Lass dein Kind zuerst dem Kuscheltier die Zähne putzen."],
            reflectionQuestion: "Wo könnte dein Kind beim Putzen ein Stück Kontrolle behalten?");

    /// <summary>Homework chunk for school children – a typical distractor with the wrong age band.</summary>
    public static PedagogyChunk HomeworkDistractor(string id = "distraktor-hausaufgaben") =>
        Create(
            id,
            topic: "Hausaufgabenfrust in der Grundschule",
            minAgeYears: 7,
            maxAgeYears: 10,
            tags: ["hausaufgaben", "grundschule", "lernen"],
            situationTriggers: ["Jeden Nachmittag eskaliert der Streit über die Hausaufgaben."],
            coreConcept: "Lernfrust entsteht häufig aus Erschöpfung nach einem langen Schultag.",
            reframingPerspective: "DISTRAKTOR-HAUSAUFGABEN: Frust beim Lernen ist ein Erschöpfungssignal.",
            actionableIdeas: ["Plane vor den Hausaufgaben eine echte Pause mit Snack ein."],
            reflectionQuestion: "Was bräuchte dein Kind vor den Hausaufgaben, um aufzutanken?");
}
