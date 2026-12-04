# ADR-0004: Vierstufiger Coaching-Gesprächsbogen, FileSessionStore und Coaching-Modus-Transparenz

**Datum:** 2026-11-29  
**Status:** Accepted  
**Entscheider:** David, AI Assistant  

---

## Kontext

Für lokale Live-Demos sowie das gezielte Fine-Tuning von Prompts und pädagogischen Chunks zeigten sich nach ADR-0003 vier praktische Lücken im Coaching-Flow:

1. **Verlust von Sessions & Feedback beim Neustart:** `InMemorySessionStore` hielt Gesprächsverläufe, gezogene Chunks und Sterne-Bewertungen ausschließlich im Arbeitsspeicher. Beim Beenden der App gingen wertvolle Fine-Tuning-Signale verloren, und Feedback wurde lediglich als unstrukturierte System-Nachricht ohne strenge Rating-Validierung abgelegt.
2. **Starrer 3-Turn-Dialog mit abruptem Abbruch:** Turn 1 und Turn 2 antworteten bisher mit fest codierten Standardfloskeln ohne Kontext- oder Chunk-Erdung; nach Turn 3 (`DeliveringImpulse`) sprang die State Machine sofort in `AwaitingFeedback`, sodass das UI das Eingabefeld ausblendete und Eltern auf die gerade gestellte `ReflectionQuestion` gar nicht mehr antworten konnten.
3. **Lokale OpenAI-kompatible Endpunkte (z. B. Ollama) ohne Cloud-API-Key:** `AiOptions.IsConfigured` prüfte ausschließlich auf einen gesetzten `ApiKey`, sodass lokale Ollama-Endpunkte (`http://localhost:11434/v1`) ohne echten API-Key nicht aktiviert werden konnten.
4. **Fehlende Modus-Transparenz in der Web-UI:** Bei lokalen Vorführungen war im Browser nicht sofort erkennbar, ob aktuell ein echtes LLM (und welches Modell) oder der Offline-Fallback aktiv ist.

---

## Entscheidung

### 1. Dateibasierte Session- & Feedback-Persistenz (`FileSessionStore`)
- Wir erweitern `ReflectionSession` rückwärtskompatibel um `IReadOnlyList<string> RetrievedChunkIds` (Default `[]`) und `SessionFeedback? Feedback` (`SessionFeedback(int Rating, string? Comment, DateTimeOffset SubmittedAtUtc)` mit Konstanten `MinRating = 1`, `MaxRating = 5`).
- Wir ersetzen `InMemorySessionStore` vollständig durch `FileSessionStore` (`ISessionStore`), konfiguriert über `SessionStoreOptions` (`SessionStore:StoragePath`, Default `data/sessions`) mit `.BindConfiguration(...).ValidateOnStart()`.
- Jede Session wird als lesbare, eingerückte JSON-Datei (mit unescaped Umlauten über `JavaScriptEncoder.Create(UnicodeRanges.BasicLatin, UnicodeRanges.Latin1Supplement)`) unter `data/sessions/{sessionId}.json` mit `SemaphoreSlim`-Synchronisierung, Pfad-Traversierungs-Schutz, atomarem Schreiben (`.tmp` + `File.Move(..., overwrite: true)`) und `[LoggerMessage]`-Fehlerbehandlung persistiert. `SessionState` (und `ChunkDomain`) wird per generischem `[JsonConverter(typeof(JsonStringEnumConverter<TEnum>))]` als lesbarer String serialisiert.
- `FeedbackHandler` validiert `Rating` strikt auf `1..5` (`400 Bad Request` als RFC-9457-`ProblemDetails`) und speichert das strukturierte `SessionFeedback`-Objekt direkt in `session.Feedback`.
- `ElternAnkerApiFactory` isoliert sowohl `VectorStore:StoragePath` als auch `SessionStore:StoragePath` in getrennten Temp-Unterverzeichnissen, sodass Tests niemals produktive Datenordner berühren.

### 2. Stimmiger 4-Turn-Coaching-Gesprächsbogen (`DialogStateMachine` & `IRagEngine`)
Wir erweitern `SessionState` um den Zwischenzustand `Reflecting` zu einem vollständigen 4-Turn-Bogen:
`CollectingContext` $\rightarrow$ `HypothesisFallback` $\rightarrow$ `DeliveringImpulse` $\rightarrow$ `Reflecting` $\rightarrow$ `AwaitingFeedback`.

`IRagEngine` (implementiert von `AiRagEngine` mit geloggtem Laufzeit-Fallback auf `StubRagEngine`) verantwortet alle vier Phasen:
1. **Turn 1 (`GenerateClarifyingQuestionAsync`):** Empathische Spiegelung der Schilderung + genau eine klärende Fokusfrage (`SingleQuestionGuardrail.Enforce`).
2. **Turn 2 (`GenerateHypothesisAsync`):** `DialogStateMachine` führt bereits hier `IPedagogyVectorStore.SearchAsync` über den aggregierten User-Kontext + `ChildAgeYears` aus. Sowohl `AiRagEngine` (über `ToCoachingContext()`) als auch `StubRagEngine` formulieren eine thematisch geerdete Bedarfs-Hypothese + genau eine Stimmigkeits-Frage.
3. **Turn 3 (`GenerateImpulseAsync`):** Liefert Perspektivwechsel, konkreten Impuls und genau eine `ReflectionQuestion`, speichert die gezogenen Chunk-IDs in `session.RetrievedChunkIds` und wechselt in `SessionState.Reflecting`.
4. **Turn 4 (`GenerateClosingAsync`):** Reagiert auf die Reflexionsantwort des Elternteils mit einer warmen, stärkenden Würdigung und wechselt in `SessionState.AwaitingFeedback`. `SingleQuestionGuardrail.StripQuestions` garantiert programmatisch die **Null-Fragen-Regel** im Abschluss (keine unquotierten Fragezeichen), bevor sich die Feedback-Leiste öffnet.

### 3. Lokale Endpunkte ohne Cloud-API-Key (`AiOptions`)
- `AiOptions.IsConfigured` ist `true`, sobald entweder ein `ApiKey` oder eine gültige absolute HTTP(S)-`Endpoint`-URI (z. B. `http://localhost:11434/v1` für Ollama) konfiguriert ist.
- Fehlt bei lokalem `Endpoint` der `ApiKey`, liefert `AiOptions.ResolveApiKey()` den internen Platzhalter `"local"`. Sind weder `ApiKey` noch `Endpoint` gesetzt, bleibt die App im Offline-Fallback.
- `ElternAnker.ServiceDefaults` abonniert den `Microsoft.Extensions.AI`-Telemetrie-Namen (`Experimental.Microsoft.Extensions.AI`) per `.AddSource(...)` und `.AddMeter(...)`, sodass LLM- und Embedding-Spans sowie Token-Metriken im Aspire-Dashboard sichtbar sind.

### 4. Status-Endpunkt & Web-UI-Anpassungen
- Der neue VSA-Slice `GET /api/sessions/status` (`Features/Sessions/GetStatus/`, `IQueryHandler<GetStatusQuery, CoachingStatusResponse>`) meldet `IsAiActive`, `ActiveModeLabel` und `ChatModel`.
- `wwwroot/index.html` zeigt im Header ein dezentes Status-Badge (`✨ KI aktiv (<Modell>)` vs. `🧩 Offline-Fallback`), unterstützt den Zustand `'Reflecting': '🌱 Eigene Reflexion'` mit aktivem Eingabefeld (Placeholder *„Dein Gedanke zur Reflexionsfrage …“*) und blendet die Sterne-Bewertungsleiste erst nach Turn 4 (`AwaitingFeedback`) ein.

### 5. Zweistufiger LLM-Fallback & Laufzeit-Transparenz (Nachtrag)
- `AiOptions` ergänzt das optionale `FallbackChatModel` (Standard `gemini-2.5-flash`) mit Prüfung `HasDistinctFallbackChatModel` sowie schlanke Resilienz-Defaults (`MaxRetries = 1`, `NetworkTimeoutSeconds = 25` für `OpenAIClientOptions`), damit ein Failover bei `HTTP 503`/`429` zügig greift.
- Bei konfiguriertem abweichendem Fallback-Modell komponiert `ConfiguredAiClients` zwei OpenTelemetry-instrumentierte `IChatClient`-Instanzen über die `DelegatingChatClient`-Middleware `FallbackChatClient` (`.AsBuilder().UseFallback(...)`), die bei Provider-Fehlern oder leerer Primärantwort einmalig geloggt auf `FallbackChatModel` ausweicht und `ChatResponse.ModelId` befüllt.
- `IRagEngine` liefert typisiert `RagGenerationResult(Message, UsedOfflineFallback, ModelUsed)` (unter Auswertung von `ChatResponse.ModelId` / `ChatClientMetadata`): Erst wenn die gesamte LLM-Pipeline fehlschlägt, fällt `AiRagEngine` geloggt auf `StubRagEngine` (`UsedOfflineFallback = true, ModelUsed = null`) zurück.
- `DialogTurnResult` und `ChatResponse` reichen `UsedOfflineFallback` und `ModelUsed` bis an die Web-UI durch. Im aktiven KI-Modus zeigt `wwwroot/index.html` bei `usedOfflineFallback === true` eine dezente System-Hinweismeldung im Chat an und aktualisiert das Header-Badge/Tooltip, sobald `FallbackChatModel` einspringt.
- `ImpulseSystemPrompt` weist explizit auf ein warmes, wertschätzendes Aufgreifen bei Ablehnung der Hypothese („nein“ / „nicht ganz“) hin, und `StubRagEngine.GenerateImpulseAsync` formuliert den Notfall-Impuls als warmen Fließtext ohne technische Listen-Präfixe.

---

## Konsequenzen

**Positiv:**
- **Nachvollziehbares Fine-Tuning:** Jede Session liegt als lesbare JSON-Datei inklusive Gesprächsverlauf, `retrievedChunkIds`, `childAgeYears` und strukturiertem `feedback` lokal vor.
- **Natürlicher Coaching-Bogen:** Eltern können die Reflexionsfrage aus Turn 3 tatsächlich beantworten und erhalten einen ruhigen, fragenfreien Tagesabschluss, statt abrupt abgeschnitten zu werden.
- **Null-Konfigurations-Fallback & lokale LLMs:** Cloud-APIs, lokales Ollama ohne Key und Offline-Fallback funktionieren ohne Codeänderungen; das Header-Badge macht den Modus bei Demos sofort transparent.
- **Schlankere Codebasis:** `InMemorySessionStore` entfällt vollständig (YAGNI).

**Negativ / Trade-offs:**
- Zusätzlicher zweiter Retrieval-Aufruf in Turn 2 (`HypothesisFallback`) erhöht bei aktivem Embedding-Generator die Anzahl der Suchanfragen um 1 pro Session (bei lokal gecachten Chunk-Embeddings jedoch nur 1 Query-Embedding).
- Dateibasierte JSON-Sessions unter `data/sessions/` sind für lokale Entwicklung, Demos und Fine-Tuning ideal, müssen für Multi-Instanz-Produktivbetrieb später durch eine Datenbank-Implementierung von `ISessionStore` ersetzt werden.

**Neutral:**
- `SessionState` wird als JSON-String serialisiert, wodurch API-Antworten, Web-UI-State-Checks und Session-JSON-Dateien konsistent bleiben.

---

## Alternativen (abgelehnt)

| Alternative | Ablehnungsgrund |
|---|---|
| **Beibehalten von `InMemorySessionStore` parallel zu `FileSessionStore`** | Verstößt gegen YAGNI; isolierte Tests laufen über Temp-Ordner in `ElternAnkerApiFactory` genauso schnell und deterministisch. |
| **SQLite / EF Core bereits in dieser Ausbaustufe** | Unnötiger Migrations- und Infrastruktur-Overhead für lokale Fine-Tuning-Analysen, bei denen direkt lesbare JSON-Dateien unter `data/sessions/` deutlich ergonomischer sind. |
| **Abschlussfrage im Prompt verbieten ohne Code-Guardrail** | LLMs hängen trotz System-Prompt gelegentlich höfliche Rückfragen an; `SingleQuestionGuardrail.StripQuestions` sichert die Null-Fragen-Regel deterministisch ab. |

---

## Referenzen

- [ADR-0002: Auslagerung von ElternAnker.Infrastructure](0002-infrastructure-separation-and-ai-reflection-engine.md)
- [ADR-0003: PedagogyChunk v2 und Hybrid-AI-RAG](0003-chunk-v2-and-hybrid-ai-rag.md)
- [Chunking-Strategie (`docs/CHUNKING_STRATEGY.md`)](../CHUNKING_STRATEGY.md)
