# ADR-0003: PedagogyChunk v2 (11-Felder-Schema), ID-Kollisionsschutz und Hybrid-AI-RAG via Microsoft.Extensions.AI

**Datum:** 2026-11-29  
**Status:** Accepted  
**Entscheider:** David, AI Assistant  

---

## Kontext

Mit wachsender Wissensbasis aus destillierten Podcast-Folgen und Fachbeiträgen (vgl. `docs/CHUNKING_STRATEGY.md`) reichte das ursprüngliche 7-Felder-Schema von `PedagogyChunk` sowie das rein lexikalische Retrieval auf Basis der letzten User-Nachricht nicht mehr aus:

1. **Vokabular-Kluft & fehlende Filterung:** Ein unstrukturiertes `AgeRange`-Stringfeld (`"2-5"`) und fehlende Alltagstrigger führten zu fehleranfälligem Regex-Parsing und schlechtem Matching zwischen Eltern-Alltagssprache und Fachbegriffen.
2. **ID-Kollisionen bei Batch-Importen:** Unabhängige Extraktionsläufe über viele Podcast-Folgen können identische Slugs (z. B. `wutanfall-begleiten`) für unterschiedliche Inhalte erzeugen; naives Überschreiben würde kuratiertes Wissen stillschweigend zerstören.
3. **Kontextverlust in mehrstufigen Dialogen:** Im Coaching-Turn (`DeliveringImpulse`) sendete der Elternteil oft nur eine kurze Bestätigung (*„Ja, total“*), während das eigentliche Problem in Turn 1 beschrieben wurde und das Kindesalter hartcodiert (`4`) war.
4. **Schrittweiser Übergang zu KI-Coaching & Embeddings:** Die Plattform soll über beliebige OpenAI-kompatible Endpunkte (OpenAI, Gemini OpenAI-Endpoint, Ollama) mit Embeddings und LLM-Coaching arbeiten können, gleichzeitig aber **ohne API-Key** lokal und in CI jederzeit fehlerfrei lauffähig bleiben (*Graceful Degradation*).

---

## Entscheidung

### 1. Verbindliches 11-Felder-Domänenmodell (`PedagogyChunk` v2)
Wir stellen `PedagogyChunk` in `ElternAnker.Infrastructure.Domain` auf das dreischichtige 11-Felder-Schema um:
- **Klassifikation & Filter:** `Id` (ASCII-Kebab-Slug), `Domain` (`ChunkDomain` Enum, aktuell `Child`, als String serialisiert), `MinAgeYears` (`int`, `0–18`), `MaxAgeYears` (`int`, `0–18`).
- **Retrieval-Schicht:** `Topic`, `Tags`, `SituationTriggers`.
- **Coaching-Kern:** `CoreConcept`, `ReframingPerspective`, `ActionableIdeas`, `ReflectionQuestion`.

Wir trennen Suche und Prompting über zwei explizite Projektionen:
- `BuildSearchText()` kombiniert ausschließlich `Topic`, `Tags`, `SituationTriggers` und `CoreConcept` für Suche und Embeddings.
- `ToCoachingContext()` (`ChunkCoachingContext`) projiziert ausschließlich `CoreConcept`, `ReframingPerspective`, `ActionableIdeas` und `ReflectionQuestion`, sodass kein Retrieval-Ballast im LLM-Prompt landet.

### 2. Deterministischer ID-Kollisionsschutz & strenge Upload-Validierung
- `PedagogyChunkValidator` prüft vor jeder Persistierung alle Pflichtfelder, Slug-Format (`[GeneratedRegex]`), `0 <= MinAgeYears <= MaxAgeYears <= 18` sowie nicht-leere Listen; Verstöße liefern `400 Bad Request` (`ProblemDetails`, RFC 9457).
- `FilePedagogyVectorStore` berechnet einen deterministischen SHA-256-Content-Hash über alle Inhaltsfelder (ohne `Id`):
  - Gleiche `Id` + identischer Inhalt $\rightarrow$ **idempotentes Update** (kein Duplikat).
  - Gleiche `Id` + abweichender Inhalt $\rightarrow$ bestehender Chunk bleibt unangetastet; der neue Chunk erhält deterministisch das Suffix `{id}-{shortHash}` (8 Hex-Zeichen).

### 3. Kindesalter & aggregierter Gesprächskontext in der Session
- `ReflectionSession` speichert `ChildAgeYears` (über `StartSessionRequest` optional mit `0–18` validiert, Standardwert `4`).
- `DialogStateMachine` bündelt im Zustand `DeliveringImpulse` alle bisherigen User-Nachrichten aus `ConversationHistory` als Suchquery und übergibt `session.ChildAgeYears` an `IPedagogyVectorStore.SearchAsync`.

### 4. Hybrid-Retrieval & LLM-Coaching über `Microsoft.Extensions.AI` mit Graceful Degradation
- Wir binden die MIT-lizenzierten Pakete `Microsoft.Extensions.AI`, `Microsoft.Extensions.AI.OpenAI` und `System.Numerics.Tensors` in `ElternAnker.Infrastructure` ein.
- Konfiguration erfolgt typisiert über `AiOptions` (Sektion `Ai` mit `Endpoint`, `ApiKey`, `ChatModel`, `EmbeddingModel`) per `IOptions<AiOptions>` + `.ValidateOnStart()`.
- **Hybrid-Retrieval:** Ist `IEmbeddingGenerator<string, Embedding<float>>` verfügbar, berechnet `FilePedagogyVectorStore` den Embedding-Vektor über `BuildSearchText()`, persistiert ihn optional im JSON (rückwärtskompatibel zu reinen 11-Felder-Uploads; fehlende Vektoren bereits vorhandener Chunks werden bei der ersten KI-Suche automatisch nachberechnet und auf Platte zurückgeschrieben) und kombiniert `TensorPrimitives.CosineSimilarity` mit gewichtetem Lexik-Scoring (inkl. Stoppwort-Filter) und numerischem Alters-Bonus.
- **LLM-Coaching & Single-Question-Guardrail:** Ist `IChatClient` verfügbar, nutzt `IRagEngine` `AiRagEngine` (warme Du-Form, keine Quellennennung, wörtliche Beispielsätze ans Kind erwünscht, ausschließlich `ChunkCoachingContext`). `SingleQuestionGuardrail` ignoriert Fragezeichen innerhalb geschlossener Zitatspannen (Beispielsätze ans Kind) und stellt sowohl in `AiRagEngine` als auch in `DialogStateMachine` programmatisch sicher, dass an den Elternteil pro Turn maximal eine Frage gestellt wird.
- **Graceful Degradation & Laufzeit-Resilienz:** Ohne konfigurierten `ApiKey` startet die Anwendung fehlerfrei im lokalen Fallback-Modus (lexikalisches/Alters-Scoring + `StubRagEngine`). Auch bei transienten Provider- oder Netzwerkfehlern zur Laufzeit fallen Embedding-Berechnung und `AiRagEngine` geloggt auf den lokalen Fallback zurück, statt HTTP-500-Fehler auszulösen.

---

## Konsequenzen

**Positiv:**
- **Hohe Retrieval-Qualität:** Alltagssprache und Fachkonzepte greifen durch `SituationTriggers`, Stoppwort-Filter, Altersabgleich, Multi-Turn-Kontext und optionale Embeddings präzise ineinander.
- **Kein Datenverlust bei Podcast-Imports:** Deterministisches Content-Hash-Suffixing verhindert stilles Überschreiben bei Slug-Kollisionen.
- **Anbieter-Unabhängigkeit & CI-Tauglichkeit:** Durch `Microsoft.Extensions.AI` und OpenAI-kompatible Endpunkte ist der Modellanbieter austauschbar; Tests laufen 100 % offline mit schlanken Fakes.
- **Kognitiv entlastender Dialog:** Die Single-Question-Guardrail verhindert doppelte Fragen durch LLM + State-Machine.

**Negativ / Trade-offs:**
- Legacy-Chunk-Dateien im alten 7-Felder-Format werden beim Laden übersprungen und müssen im neuen 11-Felder-Format bereitgestellt werden.
- Optionale Embedding-Vektoren vergrößern die persistierten JSON-Dateien lokal auf der Platte (für spätere Skalierung auf eine Vektor-Datenbank wie pgvector/Qdrant vorbereitet).

**Neutral:**
- Alle Session- und Chunk-Endpunkte verwenden einheitlich `TypedResults` und RFC-9457-`ProblemDetails`.

---

## Alternativen (abgelehnt)

| Alternative | Ablehnungsgrund |
|-------------|-----------------|
| **Semantic Kernel / LangChain-Port** | Deutlich höherer Abhängigkeits- und Abstraktions-Overhead als das schlanke, offizielle `Microsoft.Extensions.AI`. |
| **Hartes Überschreiben bei gleicher Chunk-ID** | Führt bei unabhängigen Podcast-Extraktionen über viele Folgen zu unbemerktem Datenverlust. |
| **Verpflichtender API-Key beim App-Start** | Erschwert lokales Onboarding, Offline-Entwicklung und deterministische CI-Pipelines unnötig. |
| **Vollständiges Chunk-JSON im LLM-Prompt** | Verschwendet Kontext-Tokens durch Retrieval-Metadaten (`Id`, `Tags`, `SituationTriggers`) und verwässert den Coaching-Fokus. |

---

## Referenzen

- [Chunking-Strategie (`docs/CHUNKING_STRATEGY.md`)](../CHUNKING_STRATEGY.md)
- [ADR-0002: Auslagerung von ElternAnker.Infrastructure](0002-infrastructure-separation-and-ai-reflection-engine.md)
