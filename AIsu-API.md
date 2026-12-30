# AIsu game-to-server HTTP API

With `Endpoint=AIsu`, the game initiates both requests. It never needs a listening port. See [AIsu setup](AIsu.md) for installation.

| Request | When | Successful response |
| --- | --- | --- |
| `POST /api/xunity` | XUnity submits one or more texts | A JSON object keyed by item ID |
| `POST /api/poll` | The active endpoint checks for dashboard commands, even when idle | `{}` or one command |

This reference includes the extended identity fields and live bridge. Earlier builds can omit those fields and polling entirely. There is no version negotiation.

## Transport and shared fields

The default base URL is `http://127.0.0.1:5724`. The game reads `[AIsu] Port` at startup. Both requests use UTF-8 JSON and these headers.

```http
Content-Type: application/json; charset=utf-8
X-AIsu: 1
```

Keep the server on loopback. The fixed header is public and provides no authentication. Poll responses can change game settings and translations.

| Field | Meaning |
| --- | --- |
| `from`, `to` | Required language strings, each 1–32 ASCII letters, digits, underscores or hyphens. A server profile can override this pair. |
| `game` | Executable stem, for example `Example` for `Example.exe`. Can be empty when unavailable. |
| `profile` | Trimmed INI override. An empty string selects automatic routing. Keep profile names within 80 characters. |
| `executable` | Optional absolute Windows path to the game executable. |
| `product`, `company`, `identifier`, `version` | Optional Unity application strings captured at startup. Version is informational. |

The fork sends extended identity fields only when `SendMetadata=True` and `game` is available. Both routes can create profiles. The Node server prefers an explicit profile, then a linked path, then a unique RJ code from the filename or four nearest parent folders. It can also match Unity identity or a unique legacy executable stem. Set `Profile` explicitly to resolve ambiguity. With no identity, the active dashboard profile applies.

The server can look up an RJ code on DLsite when enabled. Installation paths stay local. The game sends neither a provider key nor a separate catalog request.

## POST /api/xunity

Use the same envelope for single items and batches. No prior poll or session ID is required.

```json
{
  "game": "Example",
  "profile": "",
  "executable": "C:\\Games\\Example\\Example.exe",
  "product": "Example",
  "company": "Example Studio",
  "identifier": "org.example.game",
  "version": "1.0",
  "from": "ja",
  "to": "en",
  "items": [
    {
      "id": 0,
      "text": "はじめから",
      "queueMs": 4,
      "stabilizationMs": 52,
      "path": "/Canvas/Menu/Start/Text",
      "component": "TMPro.TextMeshProUGUI",
      "scene": 1,
      "before": "",
      "after": ""
    },
    {
      "id": 1,
      "text": "終了",
      "before": "",
      "after": ""
    }
  ]
}
```

`items` contains 1–64 entries. The fork defaults to 16 items per batch and four concurrent requests. IDs restart at zero for each request.

| Item field | Contract |
| --- | --- |
| `id` | Required integer equal to the zero-based array index. |
| `text` | Required nonempty string after XUnity preprocessing. Preserve placeholders and escapes. |
| `queueMs` | Optional integer milliseconds from job creation to request construction. |
| `stabilizationMs` | Optional integer milliseconds spent waiting for component text to settle before queueing. |
| `path`, `component`, `scene` | Optional GameObject hierarchy path, component type name and integer scene scope. Unknown values can be empty strings and `-1`. |
| `before`, `after` | Optional adjacent parsed fragments. Use as context only. Up to 256 characters per side can go to the model. |

With `SendMetadata=False`, the fork omits hierarchy, component, scene and fragment fields. Timing fields may still be present. The server limits each item string to 65,536 UTF-16 code units.

**HTTP 200** returns one nonempty string for every ID. JSON keys are strings. The client reconstructs order by ID, so this reversed response is valid.

```json
{
  "1": "Quit",
  "0": "Start"
}
```

Missing, extra or empty results invalidate the batch. If one item fails, the server returns HTTP 503 with `{"error":"Translation unavailable"}`. Other items may already be cached. XUnity can retry individually or use a configured fallback. Never return an error message as translated text.

## How dashboard edits reach a running game

**Save translation** sends an update from both Memory and the **Edit in memory** dialog opened from Context or Monitor. The game must be running the bridge-enabled fork with `Endpoint=AIsu`. Open **XUnity** in the dashboard and check that the game appears under the selected profile and effective language pair.

| Dashboard action | Browser request to Node | What Node queues |
| --- | --- | --- |
| Save translation | `POST /api/entry` | Saves the source and destination to memory and queues the edited text immediately. Keep the original source unchanged to update the same line. |
| Retranslate or process selected | `POST /api/process` | Queues each successful result when it finishes. A locked entry sends its saved value without calling the model. Failed translations send nothing. |
| Send to XUnity or Send saved to XUnity | `POST /api/push` | Resends the saved memory value, falling back to the latest completed or cached job for that source. Reports an error if no matching game or translation is available. |

Node applies the profile's word wrapping and puts a separate `{id, src, dst}` command in each matching session's in-memory queue. **The game fetches the command** in the response to its next [poll](#post-apipoll), even if no new text is being translated. The fork updates its caches on the Unity thread, refreshes matching active components that still contain the original or previous translation, and queues a write to the generated translation file. The next poll acknowledges the command. The file watcher is independent of this exchange.

### If an edit does not appear

- Saving to memory can succeed with no game connected. Once the game appears in **XUnity**, use **Send saved to XUnity** to replay the edit. Check pending commands and any reported error there. The server does not replay all saved translations on connection.
- With the Japanese kana filter enabled, an unlocked source containing no kana, such as `開始`, becomes a context-only entry even on manual retranslation. Save the desired translation directly or disable the filter before retranslating.
- An acknowledgement confirms command handling. If the visible component has changed, is inactive, or displays a composed line containing the edited fragment, reopen the dialogue or menu. Bulk imports and deletions do not queue translation edits.

## POST /api/poll

The game sends one poll at a time while AIsu is the current endpoint. It normally waits about one second after a response or 50 ms after a nonempty command. Translation traffic runs independently.

```json
{
  "game": "Example",
  "profile": "",
  "executable": "C:\\Games\\Example\\Example.exe",
  "product": "Example",
  "company": "Example Studio",
  "identifier": "org.example.game",
  "version": "1.0",
  "from": "ja",
  "to": "en",
  "session": "0123456789abcdef0123456789abcdef",
  "ack": "",
  "error": "",
  "settings": {
    "DelayMs": 50,
    "TypingDelayMs": 120,
    "MaxWaitMs": 60000,
    "Concurrency": 4,
    "BatchSize": 16,
    "FastPaths": "/Menu/|/Inventory/",
    "TypingPaths": "/MessageWindow/",
    "SendMetadata": true,
    "WatchFile": true,
    "EnableBatching": true,
    "MaxCharactersPerTranslation": 200,
    "MinDialogueChars": 20,
    "IgnoreWhitespaceInDialogue": true
  }
}
```

- `session` is a GUID per endpoint instance, formatted as 32 lowercase hexadecimal characters without hyphens. It distinguishes running games sharing a profile.
- `ack` and `error` start empty. Subsequent polls report the most recently handled command ID and any error message.
- `settings` is the full current snapshot. Incoming settings commands use the same schema.

### HTTP 200 response variants

**Idle.** Return `{}` when there is nothing to do.

**Translation edit.** The server can queue an edit for every connected instance with the same profile and language pair. Use the exact source string from the translation request. The destination must contain non-whitespace text.

```json
{
  "id": "d07dd435-efb1-4398-a5fa-18bdedfa3272",
  "src": "はじめから",
  "dst": "New Game"
}
```

The game updates its caches and matching active text and queues file persistence. An acknowledgement does not guarantee a completed disk flush. Local file watcher changes stay in the game.

**Settings update.** This command targets one session. Send all 13 fields, including unchanged values. The game validates the snapshot, applies it and asks the loader to save the INI. Port and profile are startup options outside this schema.

```json
{
  "id": "64a907d4-ab65-4511-b542-2c4a71c757aa",
  "settings": {
    "DelayMs": 25,
    "TypingDelayMs": 120,
    "MaxWaitMs": 60000,
    "Concurrency": 4,
    "BatchSize": 16,
    "FastPaths": "/Menu/|/Inventory/",
    "TypingPaths": "/MessageWindow/",
    "SendMetadata": true,
    "WatchFile": true,
    "EnableBatching": true,
    "MaxCharactersPerTranslation": 200,
    "MinDialogueChars": 20,
    "IgnoreWhitespaceInDialogue": true
  }
}
```

| INI section | Fields | Accepted values |
| --- | --- | --- |
| AIsu | `DelayMs`, `TypingDelayMs` | Integers from 0 to 5,000 |
| AIsu | `MaxWaitMs` | Integer from 100 to 120,000, at least both delays |
| AIsu | `Concurrency`, `BatchSize` | Integers from 1 to 16 and 1 to 64 respectively |
| AIsu | `FastPaths`, `TypingPaths` | Pipe-separated literal path fragments, at most 1,024 characters per field, no CR, LF or NUL |
| AIsu | `SendMetadata`, `WatchFile` | JSON booleans |
| Behaviour | `EnableBatching`, `IgnoreWhitespaceInDialogue` | JSON booleans |
| Behaviour | `MaxCharactersPerTranslation`, `MinDialogueChars` | Integers from 1 to 2,500 and 0 to 2,500 respectively |

### Delivery and acknowledgements

1. The server repeats the first queued command until the game acknowledges its ID. The game ignores an ID equal to its last acknowledgement.
2. On the next poll, keep the same session and set `ack` to the command ID. Send `error` as an empty string on success or the exception message on failure. Include the current settings either way.
3. A matching acknowledgement removes the command even on failure. The server retains up to 300 characters of error text and can immediately return the next command. A non-200 poll response leaves the last acknowledgement unchanged.
4. Queues live in memory. More than 10 seconds without a poll, a scope change or a server restart can discard pending commands. Resend missed edits after reconnecting.

## HTTP errors and compatibility

| Status | Meaning |
| --- | --- |
| 400 | Invalid JSON, invalid fields, ambiguous game or oversized request. The server limits the decoded body to 32 million UTF-16 code units. Inspect the JSON `error` field. |
| 403 | Host, origin or cross-site check failed. |
| 404 | Unknown route or missing/incorrect `X-AIsu` marker. |
| 503 | At least one requested translation is unavailable, including paused cache misses. |

Stock `CustomTranslate` uses `GET /translate?from=ja&to=en&text=...` for the active profile or `GET /games/<profile-uuid>/translate?from=ja&to=en&text=...` for a pinned profile. URL-encode the text. Both return plain text and require no AIsu header. Stock clients do not poll or send component metadata. Dashboard actions and provider requests are separate from the game's two POST routes.
