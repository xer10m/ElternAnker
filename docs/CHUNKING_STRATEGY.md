# Chunking-Strategie für Podcast- & Wissensquellen

Dieses Dokument beschreibt, wie gesprochene Inhalte (insbesondere YouTube-Podcasts und Fachbeiträge) für **ElternAnker** in strukturierte, abrufbare Wissensbausteine (`PedagogyChunk`) überführt werden, sowie den dazugehörigen Extraktions-Workflow mit **Google NotebookLM**.

> **Direkt zum Copy-&-Paste-Prompt für NotebookLM:**
> [`docs/prompts/notebooklm-chunk-extraction.txt`](prompts/notebooklm-chunk-extraction.txt) *(reiner Text, < 1.500 Zeichen, direkt per `Strg+A` / `Strg+C` nutzbar)*

---

## 1. Warum thematische Wissens-Destillation statt Token-Chunking?

Klassisches Sliding-Window-Chunking (z. B. das Schneiden eines YouTube-Transkripts alle 500 Tokens mit Overlap) ist für gesprochene Podcasts ungeeignet:

1. **Hoher Rauschanteil in gesprochener Sprache:** Podcasts enthalten Intros, Werbung, Smalltalk, Abschweifungen und Füllwörter. Rohe Transkript-Schnipsel verwässern Vektor-Embeddings und kosten im LLM-Prompt unnötig Tokens.
2. **Vokabular-Kluft (Eltern-Sprache vs. Fachsprache):** Erschöpfte Eltern schreiben abends im Chat *„Mein Kind spielt uns beim Anziehen gegeneinander aus“* – nicht *„Ko-Regulation in der Autonomiephase“*. Ein reiner Fachtext matcht schlecht auf Alltagsfrust; ein reines Alltagsgespräch liefert keine strukturierte Coaching-Antwort.
3. **Quellen-Unabhängigkeit:** Im Chat sollen keine Podcast-Quellen, Zeitstempel oder Host-Namen angezeigt werden. Jeder Baustein muss zeitlos, neutral und eigenständig verständlich sein.

**Unser Grundprinzip:**
* **1 Chunk = 1 inhaltlich abgeschlossenes Alltagsthema / Dilemma** (typischerweise **3 bis 7 Chunks** pro relevanter Podcast-Folge).
* Relevanz-Gatekeeping bereits bei der Extraktion: Folgen oder Abschnitte ohne klaren Kinder-/Familienbezug erzeugen keine Chunks (`[]`).

---

## 2. Aufbau eines Chunks (3 Funktions-Schichten, 11 Felder)

Jedes Feld im Ziel-Schema erfüllt gezielt entweder eine **Filter-**, **Retrieval-** oder **Coaching-Aufgabe** – ohne inhaltliche Dopplungen zwischen den Feldern:

### Schicht A: Klassifikation & Filterung
| Feld | Typ | Regeln & Zweck |
|---|---|---|
| `id` | `string` | Sprechender ASCII-Kebab-Slug (`ae`/`oe`/`ue`, keine Sonderzeichen), z. B. `"autonomiephase-geh-weg-komm-her"`. Dient als lesbarer Bezeichner. |
| `domain` | `string` | Aktuell fest `"Child"` (Themen rund um Kinder & Eltern-Kind-Alltag). Vorbereitet für spätere Erweiterungen wie `"ParentSelf"` oder `"Partnership"` ohne Schema-Bruch. |
| `minAgeYears` | `int` | Unteres sinnvolles Kindesalter in ganzen Jahren (`0–18`), abgestimmt auf die **konkreten Beispiele** im Chunk. |
| `maxAgeYears` | `int` | Oberes sinnvolles Kindesalter in ganzen Jahren (`0–18`). Kein pauschales `0–18`, wenn Beispiele z. B. ums Wickeln oder Grundschule kreisen. |

### Schicht B: Semantisches & Lexikalisches Retrieval („Eltern-Sprache“)
| Feld | Typ | Regeln & Zweck |
|---|---|---|
| `topic` | `string` | Prägnanter Titel des Themas (5–10 Wörter). |
| `tags` | `string[]` | 3–6 kleingeschriebene Schlagworte mit **echten deutschen Umlauten** (`ä`/`ö`/`ü`), z. B. `["überforderung", "wutanfall", "autonomiephase"]`. |
| `situationTriggers` | `string[]` | **Wichtigster Retrieval-Anker:** 3–5 Sätze in ungefilterter Ich-Alltagssprache gestresster Eltern, geschlechtsneutral (*„mein Kind“*), ohne Fachjargon. Überbrückt die Lücke zwischen Chat-Eingabe und Fachkonzept. |

### Schicht C: Redundanzfreier Coaching-Kern
| Feld | Typ | Regeln & Zweck |
|---|---|---|
| `coreConcept` | `string` | **3–4 Sätze (ca. 50–80 Wörter):** Entwicklungspsychologischer/pädagogischer Hintergrund **inklusive** der konkreten Dynamik und zentralen Sprachbilder/Metaphern aus der Quelle (sachlich, ohne Du-Ansprache). Ersetzt ein separates Zusammenfassungsfeld und spart ~35 % Tokens. |
| `reframingPerspective` | `string` | **1–2 kurze Kernsätze (Du-Form):** Entlastender Perspektivwechsel fürs Herz, der Schuldgefühle und Abwehr herausnimmt – ohne `coreConcept` zu wiederholen. |
| `actionableIdeas` | `string[]` | **2–3 konkrete Mikro-Impulse (Du-Form):** Sofort im Alltag umsetzbare Handlungsideen, idealerweise mit wörtlichen Beispielsätzen für Eltern. |
| `reflectionQuestion` | `string` | **Genau 1 Frage (Du-Form):** Offene, sanfte Reflexionsfrage im Möglichkeitsstil (ohne Unterstellungen), passend zur *Single-Question-Guardrail* der Dialog-State-Machine. |

---

## 3. Technische Verarbeitung im Backend (vgl. [ADR-0003](adr/0003-chunk-v2-and-hybrid-ai-rag.md))

1. **Getrennte Verwendung für Suche vs. LLM-Prompt:**
   * **Such-/Embedding-Text (`PedagogyChunk.BuildSearchText()`):** Kombiniert `topic`, `tags`, `situationTriggers` und `coreConcept`. So greifen sowohl Alltagsbeschreibungen (*„trauriger Smiley im Heft“*) als auch Konzepte (*„Konditionierung“, „Selbstwert“*).
   * **Prompt-Kontext im Coaching-Turn (`PedagogyChunk.ToCoachingContext()`):** Übergibt ausschließlich `coreConcept`, `reframingPerspective`, `actionableIdeas` und `reflectionQuestion` (~200–250 Tokens pro Chunk) ohne Retrieval-Metadaten.
2. **Kollisionsschutz bei `id` über viele Folgen hinweg:**
   * Da einzelne Extraktionsläufe frühere Folgen nicht kennen, können ähnliche Themen über 50+ Podcast-Folgen identische Slugs erzeugen.
   * `FilePedagogyVectorStore` berechnet beim Upload einen deterministischen SHA-256-Content-Hash: Identischer Inhalt wird idempotent aktualisiert; abweichender Inhalt unter derselben `id` erhält automatisch das Suffix `{id}-{8-char-hash}`, sodass bestehende Chunks niemals stillschweigend überschrieben werden.
3. **Zitatsichere Single-Question-Guardrail:**
   * Wörtliche Beispielsätze ans Kind in `actionableIdeas` dürfen Fragezeichen in Anführungszeichen enthalten (`'…?'`, `„…?“`); `SingleQuestionGuardrail` ignoriert Fragezeichen innerhalb geschlossener Zitate und begrenzt nur direkte Fragen an den Elternteil auf maximal eine pro Turn.

---

## 4. Referenz-Beispiel (Gold-Standard)

```json
{
  "id": "klassenclown-humor-als-bindung",
  "domain": "Child",
  "topic": "Humor und Klassenclown-Verhalten als Bindungsangebot und Stärke verstehen",
  "minAgeYears": 6,
  "maxAgeYears": 10,
  "tags": [
    "humor",
    "klassenclown",
    "grundschule",
    "zugehörigkeit",
    "selbstwert"
  ],
  "situationTriggers": [
    "Mein Kind bringt im Unterricht ständig alle zum Lachen und stört damit massiv den Ablauf.",
    "Die Lehrkraft hat mich angesprochen, dass mein Kind den Klassenclown spielt und keine Grenzen kennt.",
    "Mein Kind hört erst auf Faxen zu machen, wenn auch die allerletzte Person in der Klasse gelacht hat.",
    "Zu Hause ist mein Kind unser Sonnenschein, aber in der Schule eckt es mit seiner Witzigkeit total an."
  ],
  "coreConcept": "Wenn Kinder in der Schule die Rolle des Klassenclowns einnehmen, steckt dahinter oft der vertraute Versuch, über Fröhlichkeit und Witz Verbindung herzustellen. Das Kind hält bildlich gesprochen sein Herzchen in die Gruppe, weil es über Jahre gelernt hat, dass Humor ihm Sicherheit, Anerkennung und einen festen Platz schenkt. Im ernsten Schulkontext wird diese wertvolle Gabe jedoch schnell als störend oder gar respektlos abgewertet. Statt Böswilligkeit zeigt sich hier ein Kind, das seine bewährte Strategie für Kontakt nutzt.",
  "reframingPerspective": "Der Humor deines Kindes ist eine wunderbare soziale Ressource und keine gezielte Respektlosigkeit. Es möchte dazugehören und Freude schenken, sucht aber noch nach dem passenden Rahmen dafür.",
  "actionableIdeas": [
    "Würdige den Witz deines Kindes zunächst positiv, bevor du Grenzen besprichst: 'Ich liebe es, wie herzlich du Menschen zum Lachen bringen kannst.'",
    "Entwickelt gemeinsam feine Signale für den Übergang: 'Lass uns überlegen, wie du merken kannst, wann die Klasse wieder Konzentration und Ruhe braucht.'"
  ],
  "reflectionQuestion": "Welche wertvolle Qualität oder welches Bedürfnis nach Verbindung könnte sich hinter dem Wunsch deines Kindes verbergen, andere zum Schmunzeln zu bringen?"
}
```

---

## 5. Workflow mit Google NotebookLM

### Schritt-für-Schritt-Anleitung
1. **Quellen importieren:** YouTube-Videos der Playlist in ein Google NotebookLM-Notizbuch einfügen.
2. **Einzelfolge auswählen (wichtig!):** Links in der Quellenleiste immer **nur 1 einzelne Folge** (maximal 2 kurze Folgen) per Häkchen aktivieren. Sind viele Videos gleichzeitig ausgewählt, durchsucht NotebookLM nur Teil-Ausschnitte und überspringt wertvolle Details.
3. **Prompt ausführen:** Den untenstehenden Prompt (oder den Dateiinhalt aus [`docs/prompts/notebooklm-chunk-extraction.txt`](prompts/notebooklm-chunk-extraction.txt)) in das Chatfeld kopieren und absenden *(liegt mit ~1.450 Zeichen sicher unter dem 2.000-Zeichen-Limit von NotebookLM)*.
4. **Kurz-Check vor dem Speichern:**
   * Valides JSON-Array (oder `[]` bei Folgen ohne Kinderbezug)?
   * Passen `minAgeYears` / `maxAgeYears` realistisch zu den Beispielen in `situationTriggers`?
   * Keine Namen von Podcastern/Gästen und keine `[1]`-Zitatmarker enthalten?

### Copy-&-Paste-Prompt für NotebookLM

```text
Extrahiere aus der Quelle eigenständige pädagogische Wissensbausteine zu Kindern, Entwicklung und Familienalltag (0–18 J.) für einen bindungsorientierten Eltern-Coach.

Regeln:
- Ignoriere Werbung, Smalltalk & reine Erwachsenenthemen (ohne Kinderbezug: []).
- 1 Chunk = 1 klares Thema (3–7 pro Folge), ohne Wiederholungen zwischen Chunks.
- Neutral: KEINE Namen, kein "im Podcast", KEINE Zitatmarker wie [1].
- Altersspanne muss zu den Beispielen passen (kein 0–18 bei Kleinkind-Beispielen wie Wickeln/Schuhe anziehen).
- Warm, wertfrei, keine Unterstellungen, Eltern per "Du" ansprechen.

Gib NUR ein valides JSON-Array im Codeblock aus. Felder je Objekt:
- "id": string (ASCII-Slug mit ae/oe/ue, z.B. "autonomie-gefuehlssturm")
- "domain": "Child"
- "topic": string (Titel, 5–10 Wörter)
- "minAgeYears": int (0–18)
- "maxAgeYears": int (0–18)
- "tags": string[] (3–6 Begriffe kleingeschrieben, echte Umlaute ä/ö/ü)
- "situationTriggers": string[] (3–5 Sätze in echter Ich-Sprache gestresster Eltern, geschlechtsneutral "mein Kind", kein Jargon)
- "coreConcept": string (3–4 Sätze / 50–80 Wörter: Hintergrund + konkrete Dynamik/Metapher aus der Quelle)
- "reframingPerspective": string (1–2 kurze, entlastende Kernsätze, Du-Form, keine Wiederholung von coreConcept)
- "actionableIdeas": string[] (2–3 konkrete Alltags-Impulse inkl. Beispielsätzen)
- "reflectionQuestion": string (EINE sanfte, offene Frage im Möglichkeitsstil ohne Unterstellung, Du-Form)
```
