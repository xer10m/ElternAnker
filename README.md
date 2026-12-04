# ElternAnker ⚓

> Ein KI-gestützter digitaler Begleiter für Eltern – für Reflexion im fordernden Familienalltag, fundierte kindzentrierte Handlungsimpulse und Entlastung.

---

## 🚀 Schnellstart

### Voraussetzungen
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Docker Desktop oder Podman (für Container via .NET Aspire)

### Anwendung starten (mit Aspire Dashboard)
```bash
# Startet Aspire Dashboard + API
dotnet run --project src/ElternAnker.AppHost
```
Das Aspire-Dashboard öffnet sich im Browser mit:
- Live-Logs & Distributed Tracing (OpenTelemetry)
- Health-Checks & Metriken
- Direkter Link zur API-Dokumentation

### 💬 Chat-Interface & Interaktive API-Dokumentation
- **Chat-Interface ("Abendlicht-Reflexion")**: `http://localhost:<port>/` (Single-Page Web-Interface mit Live-Modus-Badge `✨ KI aktiv` / `🧩 Offline-Fallback`, optionalem Kindesalter-Feld, vollständigem 4-Turn-Coaching-Bogen inkl. Reflexionsantwort und **„📚 Wissensbasis“**-Modal zum Hochladen eigener Chunks; Beispieldatei unter `docs/examples/sample-chunks.json`)
- **Lokale Session- & Feedback-Logs für Fine-Tuning**: Abgeschlossene und laufende Sessions werden automatisch als lesbare JSON-Dateien unter `src/ElternAnker.Api/data/sessions/{sessionId}.json` inklusive Gesprächsverlauf, `retrievedChunkIds` und strukturiertem Sterne-/Kommentar-Feedback gespeichert.
- **Scalar API-Referenz**: `http://localhost:<port>/scalar/v1` (im `Development`-Modus)
- **OpenAPI Spezifikation**: `http://localhost:<port>/openapi/v1.json`

### 🤖 KI-Konfiguration (optional)
Ohne konfigurierten API-Key oder Custom-Endpoint läuft ElternAnker sofort fehlerfrei im **lokalen Fallback-Modus** (lexikalisches + Alters-Retrieval und `StubRagEngine`). Der aktive Modus wird über `GET /api/sessions/status` sowie als Badge im UI-Header angezeigt.

Für Hybrid-Retrieval (Embeddings) und LLM-Coaching via `Microsoft.Extensions.AI` genügt das Setzen der Konfiguration per User Secrets (niemals echte Keys in `appsettings.json` committen):

```bash
# Google Gemini API (Standard-Konfiguration: gemini-4-hydrogen + Fallback gemini-2.5-flash + gemini-embedding-2 sind bereits voreingestellt):
dotnet user-secrets --project src/ElternAnker.Api set "Ai:ApiKey" "<dein-gemini-api-key>"

# Optional: eigenes sekundäres Fallback-Chatmodell (greift bei z. B. HTTP 503/429 vor dem lokalen Offline-Stub; leer lassen zum Deaktivieren):
dotnet user-secrets --project src/ElternAnker.Api set "Ai:FallbackChatModel" "gemini-2.5-flash"

# Alternativ OpenAI Cloud-API:
dotnet user-secrets --project src/ElternAnker.Api set "Ai:Endpoint" ""
dotnet user-secrets --project src/ElternAnker.Api set "Ai:ApiKey" "<dein-openai-api-key>"
dotnet user-secrets --project src/ElternAnker.Api set "Ai:ChatModel" "gpt-4o-mini"
dotnet user-secrets --project src/ElternAnker.Api set "Ai:FallbackChatModel" ""
dotnet user-secrets --project src/ElternAnker.Api set "Ai:EmbeddingModel" "text-embedding-3-small"

# Oder lokal via Ollama (ohne Cloud-API-Key – Loopback-Endpoint genügt):
dotnet user-secrets --project src/ElternAnker.Api set "Ai:Endpoint" "http://localhost:11434/v1"
dotnet user-secrets --project src/ElternAnker.Api set "Ai:ChatModel" "llama3.2"
dotnet user-secrets --project src/ElternAnker.Api set "Ai:FallbackChatModel" ""
dotnet user-secrets --project src/ElternAnker.Api set "Ai:EmbeddingModel" "nomic-embed-text"
```

---

## 🛠️ CLI & Build-Befehle

Für einheitliche Workflows über Windows, Linux und CI stehen ein `Makefile` und ein PowerShell-Skript bereit:

| Aufgabe | Windows / Linux (Make) | Windows (PowerShell) |
|---|---|---|
| **Git Hooks aktivieren** | `make setup-hooks` | `.\build.ps1 -Target setup-hooks` |
| **Bauen** | `make build` | `.\build.ps1 -Target build` |
| **Tests ausführen** | `make test` | `.\build.ps1 -Target test` |
| **Code formatieren** | `make format` | `.\build.ps1 -Target format` |
| **Format-Prüfung (CI)** | `make format-check` | `.\build.ps1 -Target format-check` |
| **API direkt starten** | `make run` | `.\build.ps1 -Target run` |

---

## 🏛️ Architektur & Struktur

Das Projekt folgt einer **Vertical Slice Architecture** (VSA):
- Code ist nach **Features/Domänen** organisiert – **nicht** nach technischen Schichten (`Controllers/`, `Services/`).
- Jedes Feature kapselt seinen eigenen Endpunkt, Handler, DTOs und Logik (z. B. `src/ElternAnker.Api/Features/Ping/`).
- Domänenmodelle, Abstraktionen und technische Adapter (VectorStore, AI/RAG, StateMachine) liegen isoliert im Projekt `src/ElternAnker.Infrastructure/`.

```
ElternAnker/
├── src/
│   ├── ElternAnker.AppHost/          ← .NET Aspire Orchestrierung
│   ├── ElternAnker.ServiceDefaults/  ← Shared Observability, OTLP, Health
│   ├── ElternAnker.Infrastructure/   ← Domain-Modelle, AI-Adapter (Microsoft.Extensions.AI), Hybrid-VectorStore, StateMachine
│   └── ElternAnker.Api/              ← Minimal-API mit Vertical Slice Architecture
│       ├── Features/
│       │   ├── Chunks/               ← Feature: Wissensbasis (lokale JSON-Persistenz unter data/chunks/)
│       │   │   ├── UploadChunks/     ← POST /api/chunks, POST /api/chunks/batch
│       │   │   └── GetChunks/        ← GET /api/chunks
│       │   ├── Health/               ← Feature: Detail-Healthcheck
│       │   ├── Ping/                 ← Feature: Referenz-Slice (Endpoint + Handler)
│       │   └── Sessions/             ← Feature: AI Parenting Reflection Coach ("Abendlicht", JSON-Persistenz unter data/sessions/)
│       │       ├── GetStatus/        ← GET /api/sessions/status
│       │       ├── StartSession/     ← POST /api/sessions/start
│       │       ├── Chat/             ← POST /api/sessions/{id}/chat (4-Turn-Coaching-Bogen)
│       │       └── Feedback/         ← POST /api/sessions/{id}/feedback
│       ├── Infrastructure/           ← API-spezifische DI-Extensions
│       ├── wwwroot/                  ← Statisches Web-Chat-Interface (Single-Page-Application)
│       └── Program.cs
├── tests/
│   └── ElternAnker.Api.Tests/        ← xUnit + Shouldly Integrationstests
│       └── Features/                 ← Test-Slices spiegeln API-Features
├── docs/
│   ├── adr/                          ← Architectural Decision Records
│   ├── examples/                     ← Beispiel-Chunks (sample-chunks.json)
│   ├── prompts/                      ← Wiederverwendbare KI-Prompts (z. B. NotebookLM-Extraktion)
│   ├── CHUNKING_STRATEGY.md          ← Strategie & Ziel-Schema für Wissensbausteine (Podcasts/RAG)
│   └── CONTRIBUTING.md               ← Entwickler-Leitfaden
├── AGENTS.md                         ← KI-Agenten-Kontext & Coding-Regeln
├── Directory.Build.props             ← Zentrale Compiler- & Analyzer-Einstellungen
└── .editorconfig                     ← Strikte C#-Code-Style-Vorgaben
```

---

## 🤖 KI- & Coding-Richtlinien

Für Mensch & KI-Assistenten gelten die Regeln in [**`AGENTS.md`**](AGENTS.md):
- File-scoped Namespaces & strikte Nullable-Behandlung
- Keine externen Heavyweight-Mediatoren (schlanke interne Handler)
- Kommerziell uneingeschränkt nutzbare Bibliotheken (Shouldly statt FluentAssertions)
