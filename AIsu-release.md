## AIsu 1.1

New installations select AIsu on localhost port 5724. This release adds cache event reporting, fast dialogue capture, runtime settings, rule updates and translation diagnostics. Use the matching dashboard for event history.

This fork of [XUnity.AutoTranslator 5.6.4](https://github.com/bbepis/XUnity.AutoTranslator/releases/tag/v5.6.4) adds an optional AIsu endpoint for local translation. Existing endpoints keep their original timing.

## Downloads

Choose **one** installation package for your game. Use **ReiPatcher** for a standalone installer for supported Unity Mono games. Extract the ZIP beside the game executable and run `SetupReiPatcherAndAutoTranslator-5.6.4.aisu.1.1.exe`. For BepInEx or MelonMod, choose the IL2CPP package only for IL2CPP games. IPA and UnityInjector packages are also included. See the [installation instructions](https://github.com/aisu-wata0/XUnity.AutoTranslator/blob/v5.6.4.aisu.1.1/README.md) for loader requirements.

Developer packages are for plugin authors. The ResourceRedirector packages are standalone builds. The optional TMP font bundle is unchanged from upstream.

## AIsu changes

- Configurable stabilization with a 50 ms initial wait and a 120 ms quiet interval for changing text. Individual component paths can use different timing.
- Concurrent local requests and native batches with validated result IDs.
- Game profiles, optional component paths, scene indices, surrounding text and timing metadata.

To use AIsu, run a compatible AIsuTranslator server separately on localhost port 5724. The Node server is separate from these XUnity packages. Set `Endpoint=AIsu` under `[Service]` and `EnableBatching=True` under `[Behaviour]`. See [configuration and rollback](https://github.com/aisu-wata0/XUnity.AutoTranslator/blob/v5.6.4.aisu.1.1/AIsu.md).

Both endpoint targets passed local transport tests. The installers and game hooks have not been tested in a live game. Back up your game files before installation.
