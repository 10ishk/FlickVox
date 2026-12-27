# FlickVox theme system

FlickVox ships **six palettes** in **Light** and **Dark** modes (12 `ResourceDictionary` files in `src/FlickVox/Themes/`):

1. **Afterglow** *(default)* — two-stop `Me` (`#6D3FD1` → `#9B2FAE`, track `#4A2A93`) and `Call` (`#C6F24E` → `#6EF0B4`, track `#E9FAB8`) gradients.
2. **Plum Lime** — solid `#6D3FD1` `Me` / `#C6F24E` `Call`.
3. **Forest Apricot** — `#17694A` `Me` / `#FFB877` `Call`.
4. **Graphite Coral** — `#0B6E75` `Me` / `#FF9478` `Call`.
5. **Berry Mint** — `#B0245F` `Me` / `#7CF0C4` `Call`.
6. **Ink and Paper** — `#4D4D57` `Me` / `#FFE45C` `Call`.

Each dictionary declares exact `Bg`, `Card`, `Raised`, `Ink`, `Muted`, `Line`, `Error` (`#B3261E` Light / `#FF8A80` Dark), `Focus` (`Me` Light / `Ink` Dark), `Me*`, and `Call*` tokens (with `#FFFFFF` text on `Me` and `#16141A` text on `Call`). In **Light** mode, the live-call capsule applies a `1 px` `Line` outline (`LiveCall.BorderThickness`).

**Mode** in `Settings > Look` selects `System default` (reads Windows `AppsUseLightTheme`), `Light`, or `Dark`. Legacy saved theme names (`MidnightViolet`, `SignalGreen`, `Ember`, `Ocean`, `NeonRose`, `Paper`, `BlushPink`, `HighContrast`, `System`) automatically migrate to `Afterglow` + `System`.

**Windows High Contrast** (`SystemParameters.HighContrast`) overrides all palettes using active Windows `SystemColors`, `3 px` borders (`Live.BorderThickness` / `LiveCall.BorderThickness`), and explicit live-state text labels (`"Only you"` / `"Call hears this"`).

**Motion & reduced motion:** Capsule and tray transitions animate an inner `Border` inside a fixed transparent window (`220 ms` ease-out morph, `120 ms` fade, `160 ms` exit). When Windows client-area animation (`SPI_GETCLIENTAREAANIMATION`) is disabled, morphs and shimmer are disabled and the Tide renders as a stepped progress line.
