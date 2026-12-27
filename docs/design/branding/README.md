# FlickVox branding

- `flickvox-logo.svg` and `flickvox-logo-256.png` define the fixed brand mark: `#1E1526` rounded tile (`rx="30"`), `#FFFFFF` wave stroke, and `#C6F24E` lime dot. The logo does not change across UI palettes or modes.
- `src/FlickVox/Assets/FlickVox.ico` embeds 16, 20, 24, 32, 40, 48, 64, 128, and 256 px PNG frames of this mark for the EXE, windows, Alt+Tab, Start Menu, and installer.
- `src/FlickVox/Assets/Branding/flickvox-icon.png` is the 256 px mark used in `README.md`; the UI renders the vector `Branding.Logo` `DrawingImage` in `Themes/Icons.xaml`.
- `flickvox-tray-{on-light,on-dark,on-high-contrast}-{ready,preparing,me,call,problem}.{svg,png}` document the 5-state tray icon system (`Ready`, `Preparing` hollow ring, `Only you` solid dot, `Call hears` `#C6F24E` tile with `#1E1526` mark, and `Problem` `!`).
- Runtime tray `.ico` assets live in `src/FlickVox/Assets/FlickVoxTray*.ico` (15 multi-size files, 16–256 px). Windows taskbar appearance (`SystemUsesLightTheme`) and Windows High Contrast select the mode independently of the app theme.
