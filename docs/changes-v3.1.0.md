## Custom keyboard lighting

Open **Keyboard → Custom** to combine up to eight layers of Solid, Breathe, Cycle and Wave. Each layer has its own zone selection, palette of up to 24 colors and blend strength.

1. Choose **Cycle**, select a swatch and click **Only this**. Set its color with the picker or hex field, then use **+ Color** to add more. **Exclude color** skips a swatch without deleting it.
2. Choose **Steps** for exact palette changes or **Fade** for blended transitions. Adjust the rate and direction for each animated layer.
3. Select keys on the map and click **Only selected**. Try adding a second **Breathe** layer on WASD. Reduce **Mix** to reveal the layer underneath.
4. Changes apply automatically. Use **Save Current** to keep the whole mix as a lighting preset.

Custom respects the zones or individual lamps exposed by your RGB keyboard. White-only and Windows-only keyboards cannot use it. Light bar sync copies a single frame. Solid-only mixes leave the animation timer off.

## Verification and downloads

All five regression suites passed. The WPF tests exercised hex editing, layer controls, zone assignment and preset persistence on simulated hardware. **Physical RGB output remains unverified.** The v3.0.2 updater accepted the signed build offline.

Download **OMI-Setup.exe** to install or **OMI.exe** for portable use. The ZIP also includes the simulated preview and documentation. Check the download against **SHA256SUMS.txt**.

To roll back, exit OMI and reinstall [v3.0.2](https://github.com/JITHINDSK1/OMI/releases/tag/v3.0.2). Back up settings and presets first because older builds cannot edit or preserve Custom layers.
