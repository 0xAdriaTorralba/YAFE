# Feasibility in Unity UI Toolkit (Unity 6)

The design needs **no backdrop blur, no box shadows and no CSS-only effects**. The chrome is solid (94 % Surface), so UI Toolkit
can draw it directly with `background-color` and `opacity`. The list below names every item that needs custom work.
Items marked **fallback** are not native; the fallback is the planned way to build them.

| Mockup element | UI Toolkit (Unity 6) | Notes / fallback |
|---|---|---|
| Solid bars, islands, panels, 1 px edges, radii 6/10/12, per-corner radius (sheet top) | Native USS: `background-color`, `border-*-width/color`, `border-*-radius` | — |
| Semi-transparent chrome over the fractal | Native: rgba colour or `opacity` | No blur needed. |
| Backdrop blur ("glass") | Not native | **Not used.** If wanted later: **fallback** = a downscaled copy of the fractal RenderTexture as the panel background. Not recommended. |
| Shadows | Not native as box-shadow | **Not used**; separation by 1 px Line/Border. |
| Fractal views, split Both / single, PiP | Native: `VisualElement` with `Background.FromRenderTexture` (or the camera stays behind a transparent panel) | The PiP needs the second view's RenderTexture at a small size; it exists already for Julia. |
| Bottom sheet with detents, drag to resize, spring | Custom element: `PointerManipulator` + `style.translate`; USS `transition` for snapping | **Fallback** for the spring: an ease-out curve `(0.32, 0.72, 0, 1)` in a USS transition. iOS spring physics is not reproduced exactly. |
| Popovers (export options), menus (page menu, Family, Algorithm) | Custom: absolute `VisualElement` on the root, placed from `worldBound` | `DropdownField`'s built-in popup looks generic; build one menu element and reuse it everywhere. |
| Segmented control, switch, stepper, sliders with a value field | `RadioButtonGroup`/`Button` group, `Toggle`, two `Button`s, `Slider` + `FloatField`, all restyled in USS | The slider gradient tracks (hue, saturation, brightness) are a `Texture2D` background on the track. |
| Swatch strip and 3D type grid | Native `ScrollView` (horizontal) and flex-wrap | Swatches are small `Texture2D` LUTs (they exist in PaletteRuntime). The type thumbnails are baked renders in Resources (like the gallery thumbnails today). |
| Line icons, 2 pt stroke | Native: `Painter2D` in `generateVisualContent` (port `LineIconShapes`) or SVG → `VectorImage` (`com.unity.vectorgraphics`) | — |
| Ubuntu with tabular digits | Native: FontAsset (TextCore) from the bundled TTFs | Ubuntu digits are already one width. |
| Safe areas (island, home indicator, landscape insets) | `Screen.safeArea` → padding on the root (the `SafeAreaFitter` logic) | WebGL in iOS Safari: `env(safe-area-inset-*)` from the template, passed to Unity through the jslib. |
| Hide status bar / dim home indicator in immersive mode | iOS player: needs a small native plugin (`prefersStatusBarHidden`, `prefersHomeIndicatorAutoHidden`) | **Fallback** on WebGL: the browser decides; immersive hides only our chrome. |
| Haptics on detent snap, toggle and swap | iOS: native plugin (`UIImpactFeedbackGenerator`) | **Fallback** on the web: none (iOS Safari has no Vibration API); `navigator.vibrate` on Android only. |
| Share sheet | iOS: native plugin (`UIActivityViewController`); web: `navigator.share` (exists today) | Desktop: copy to the clipboard + toast (exists today). |
| Press-and-hold to pick the Julia seed (touch) | Gesture layer change in `FractalGestureInput` (a hold timer of about 350 ms, then drag) | Behaviour change; see open choice 1. |
| Hover tooltips with key caps | Custom tooltip element (exists in uGUI today; port it) | — |
| Reduce Motion | Read the OS setting through a plugin (iOS) / `matchMedia('(prefers-reduced-motion)')` (web) | Then set the USS transition durations to 0 / 100 ms. |
