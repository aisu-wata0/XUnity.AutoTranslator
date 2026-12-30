# AIsu for XUnity.AutoTranslator 5.6.4

This fork is based on bf294dc. It adds a built-in endpoint selected at startup. The two DLLs replace the core in an existing matching XUnity installation. They do not include a plugin loader or a full XUnity distribution.

## Install and roll back

1. Close the game. Save a copy of the original core DLL and Config.ini outside the plugin directories. Use a matching 5.6.4 installation.
2. Find the installed XUnity.AutoTranslator.Plugin.Core.dll. With BepInEx it normally lives under `BepInEx/plugins/XUnity.AutoTranslator/`. Replace only this file with the matching build from `dist/AIsu/Mono/` for managed games or `dist/AIsu/IL2CPP/` for IL2CPP. Never install both. Keep the other XUnity dependencies.
3. Start the sibling AIsuTranslator app with start.bat. Open [the dashboard](http://127.0.0.1:5724/) and configure a provider and model on the Default profile or use an already configured profile.
4. In the dashboard's Config.ini tool, check **Use the AIsu fork**, patch a copy of the game's file and review it. Alternatively set the following entries in the existing sections. The fork leaves the existing fallback in effect. Clear FallbackEndpoint in Service if another translator should never receive game text.
5. Start the game. Select the executable's profile in the dashboard after the first uncached line. Inspect the row to see timing and component metadata. For rollback, close the game and restore your original DLL and INI.

```ini
[Service]
Endpoint=AIsu

[Behaviour]
EnableBatching=True

[AIsu]
Port=5724
Profile=
SendMetadata=True
WatchFile=True
Concurrency=4
BatchSize=16
DelayMs=50
TypingDelayMs=120
MaxWaitMs=60000
FastPaths=
TypingPaths=
```

Only Endpoint is required for defaults. Restart the game after INI changes. The endpoint connects to IPv4 loopback only. Set Profile to override automatic detection. With metadata enabled, the server matches linked executable paths and nearby RJ codes before falling back to Unity identity. Manage profiles controls automatic DLsite metadata lookup and dashboard following. With SendMetadata=False the server receives only the executable stem for automatic identification. All other profiles inherit the current Default profile and store only overrides.

## Latency and metadata

- For text components the fork waits at least one frame for hooks to finish. DelayMs sets the first quiet interval. A change during the wait restarts the timer with TypingDelayMs. Zero removes the timer but preserves the frame check. Both settings accept 0–5000 ms. MaxWaitMs bounds continuous animation and abandons unstable text without submitting an incomplete line.
- FastPaths and TypingPaths match case-insensitive literal parts of the hierarchy separated by pipes. For example, try `FastPaths=/Menu/|/Inventory/` and `TypingPaths=/MessageWindow/` after inspecting the game's paths. TypingPaths wins and starts with the longer typing interval if configured. Increase TypingDelayMs for slow typewriters. IMGUI uses XUnity's separate text comparison with DelayMs. Immediate requests may bypass stabilization.
- Inspect **Unity component and queue time**. stabilizationMs includes animation and frame time when measured. queueMs starts at job creation and ends at request construction. The server measures its own queue separately. Set the dashboard batch window to zero to remove its collection delay. Concurrency accepts 1–16 HTTP requests and BatchSize accepts 1–64 texts. XUnity's batching budget, spam checks and transport limits still apply.
- In Settings → Classification, match text, path, component type or scene index with regexes. For example, use `MessageWindow/Text$` against path for Dialogue. The first match wins. Missing scenes can appear as -1. Leave rules empty to share the Unknown category.
- The local server stores job metadata. Component paths and the executable name stay local. When available, up to 256 characters on either side of a split rich-text fragment may go to the model. SendMetadata=False omits component, scene and fragment fields. Game identity, timing and source text still go to the local server.
- XUnity still serves its own cache hits locally. Identical pending texts can share the first origin. Memory keys remain profile, language pair and source text. Classification does not create separate translations for the same text. XUnity can retry a failed batch individually or invoke a configured fallback. Pausing the server can therefore trigger endpoint failures.

## Dashboard connection

With AIsu selected, each running game polls the local server roughly once per second. The XUnity tab shows a separate settings form per game instance for its profile and language pair. Apply and save Config.ini uses the loader's own preferences writer. Timing, path matching, batching, character limits, whitespace, metadata and file monitoring apply to subsequent work. Change port and profile in the INI with the game closed. Avoid simultaneous INI edits because the loader saves its in-memory configuration.

Saving a translation or completing a manual retranslation queues an update for connected instances. On receipt the fork updates the endpoint and game caches, queues the normal append to the translation file, and refreshes active matching text that has not already changed. Edits are exact source matches. Rich-text fragments, generated variants, inactive objects and game-specific rendering may require reopening a window. An acknowledgement confirms handling in the game, not the later disk flush.

WatchFile defaults to true. The fork watches the configured output file (normally _AutoGeneratedTranslations.txt) and reads stable changes in the background. It accepts literal nonblank pairs using XUnity escaping. Later valid entries for the same source win. Deletions and invalid lines do not clear live text. Changes from disk stay in XUnity and do not overwrite dashboard memory. If Behaviour → ReloadTranslationsOnFileChange is already enabled, XUnity's broader directory reload takes precedence. Disable that option and restart to use only the selective watcher.

## Build and verify on Windows

Run `./Build-AIsu.ps1` in this checkout using PowerShell, Visual Studio Build Tools with MSBuild and Roslyn, .NET 3.5 targeting files and .NET SDK 6. The first build restores NuGet packages. Use -SkipRestore for subsequent offline builds. Only the two core DLLs are needed from the build.

In the sibling AIsuTranslator directory run `npm test`. Both compiled transport tests should run after building. They use a temporary loopback server with in-memory translations. They exercise the actual XUnity HTTP client and response parser outside Unity. They cannot validate frame timing, renderer behavior or game-specific hooks.
