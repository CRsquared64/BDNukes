# Aftermath checks

Run `dotnet run --project tests/Aftermath -c Release` with the .NET 8 SDK. The console tests compile the same climate rules and 3D density generator used in the game. They need no KSP installation.

## In-game regression checks

Use a disposable copy of a save. The asteroid check removes a vessel, and the terrain check changes the save.

1. Load an existing save without an AFTERMATH_OPTIONS node. Check that the greeting fits the screen. Choose **Keep original effects**, save and reload. The prompt should stay dismissed. In a separate save, enable Aftermath and check that asteroid destruction starts off.
2. Compare the same point on land before and after a large surface event away from a protected site. Record the centre height. Save and restart KSP, then check the height again. A preserved crater should also survive adding more ordinary scars than the configured limit.
3. Allow several game minutes for weather to build. Check snowfall with a low camera, storm cover from above and snow on uneven terrain. Fly through the cloud layer and inspect the horizon for banding. Repeat on Low quality. Open map view and return. Visit the Space Center and check that weather persists. Disable weather in the flight toolbar, then check that the overlay disappears without removing terrain.
4. Switch to an ocean observer and check spray and travelling waves. Orbit at low elevation, checking both sides, diagonal transitions and the view from overhead. Check that spray stays continuous without visible stripes. Repeat on Low. Reload before the wave expires. Its position should reflect elapsed game time. Repeat with Volumetric Explosions controlling the initial cloud to check for duplicates.
5. Switch to a Mun observer. Verify there is no snowfall. Check that debris spreads, a ring record survives reload and the vessel count stays unchanged.
6. With destruction enabled, test a standalone stock asteroid and an attached asteroid in separate cases. Compare the vessel IDs before and after saving. The attached object and active craft should remain.
7. Inspect the player log after scene changes for exceptions from the weather renderer, and compare frame time with the same camera, save and graphics settings.
