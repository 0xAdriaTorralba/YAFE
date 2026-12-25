# YAFE: Yet Another Fractal Explorer

This is my Final Degree Project made at Universitat de Barcelona for the Double degree in Mathematics and Computer Science!

YAFE lets you explore 2D and 3D fractals in the browser: **[www.0xadriatorralba.me/YAFE](https://www.0xadriatorralba.me/YAFE/)**.
You can install the website as an app on a phone or a computer. After the first visit, it also starts offline.

Find the Final Degree Project memory [here](http://diposit.ub.edu/dspace/handle/2445/178855).

## Features

### 2D fractals on the CPU
- Mandelbrot (Multibrot of any degree) and Julia sets, side by side. Click the Mandelbrot set (press and hold on a touch screen) to pick the Julia seed. Drag to pan; the wheel, the trackpad pinch or a two-finger pinch zooms.
- Families: Polynomial, Burning Ship, Tricorn (Mandelbar) and Celtic.
- Algorithms: escape time, the Henriksen algorithm (periodic orbits), and the Buddhabrot, Anti-Buddhabrot and Nebulabrot (orbit accumulation, with exposure and gamma).
- Multithreaded on desktop (threads) and on the web (Web Workers).
- Progressive render: a coarse image shows at once and becomes sharp in a few passes. The final image is the same as a one-pass render.

### 2D fractals on the GPU
- Polynomial, Burning Ship, Tricorn, Celtic, Phoenix and Newton, drawn by shaders.
- Deep zoom: double-single precision to a view width of 1e-13, and perturbation theory for the Mandelbrot set and its Julia sets to a view width of 1e-32 ([design and measurements](docs/deep-zoom/DESIGN.md)). Links and bookmarks keep the precision of a deep view. The GPU page takes up to 10 000 iterations.
- Smooth colour modes, orbit traps, and palette offset, density and cycling.

### 3D fractals on the GPU
- Mandelbulb, Sierpinski, Menger Sponge, Mandelbox, Quaternion Julia and Kaleidoscopic IFS, drawn by ray marching.
- Soft shadows, ambient occlusion, fog and colour modes. The quality goes down while the camera moves and comes back when it stops.

### Tools
- **Share a view:** the address bar always holds a link to the current view. "Copy link to this view" copies it, or opens the share sheet on a phone.
- **Bookmarks:** save views with a picture, then rename, delete or open them. A gallery of famous places opens in one tap.
- **Languages:** English, Catalan and Spanish. The app follows the language of the device; Settings has the choice ([how it works](docs/design/LANGUAGES.md)).
- **Accessibility:** all actions with the keyboard, a visible focus, texts with 4.5:1 or more, and a text size setting ([what is covered](docs/design/ACCESSIBILITY.md)).
- **Palette editor:** make your own colour gradients. They apply on the CPU and the GPU pages. Import and export JSON, Fractint `.map` and Ultra Fractal gradients.
- **Export images:** Screen, 1080p, 4K and 8K (16K on desktop), rendered in tiles. PNG or JPG.
- **Make a video:** a zoom to the view on the screen (also a deep one), or a loop of the Julia constant or of the power of the Mandelbulb. In the desktop and iPhone apps, not in the browser ([details](docs/design/VIDEO.md)).

### Interface
- One interface for every screen size, built with Unity UI Toolkit: a phone layout with a nav bar, a toolbar and sheets, and an iPad and desktop layout with floating islands, a library sidebar and an inspector. Notes: [docs/design/README.md](docs/design/README.md).
- The earlier uGUI interface is removed (December 2026). Old links with `ui=ugui` or `ui=tk` still open; the address part is ignored.

## Screenshots

These screenshots show the earlier uGUI interface.

### 2D fractals on the CPU
![2D CPU page with the options panel](docs/images/desktop-cpu2d-open.jpg "2D CPU page")

### 2D fractals on the GPU
![2D GPU page, deep in Seahorse Valley](docs/images/desktop-gpu2d-closed.jpg "2D GPU page")

### 3D fractals on the GPU
![Mandelbulb on the 3D page](docs/images/desktop-gpu3d-closed.jpg "3D GPU page")

### Buddhabrot and Nebulabrot
<p>
  <img src="docs/images/buddhabrot.jpg" alt="Buddhabrot" width="49%">
  <img src="docs/images/nebulabrot.jpg" alt="Nebulabrot" width="49%">
</p>

### Palette editor and bookmarks
![Palette editor](docs/images/desktop-palette.jpg "Palette editor")

![Bookmarks and the gallery of famous places](docs/images/desktop-bookmarks.jpg "Bookmarks")

### On a phone
<p>
  <img src="docs/images/phone-cpu2d-open.jpg" alt="2D CPU page on a phone" width="32%">
  <img src="docs/images/phone-gpu3d-open.jpg" alt="3D page on a phone" width="32%">
</p>

## Development setup

Clone this repository and open the folder with Unity 6000.7.0f1 (the version in `ProjectSettings/ProjectVersion.txt`). Install the WebGL Build Support module; the iOS app also needs iOS Build Support. Unity creates the `Library/` folder on the first import; it is not part of the repository.

The old `YAFE.unitypackage` export from 2023 is no longer in the repository. It is still in the Git history (commit `73880e3` and earlier).

## Checks and release

`.github/workflows/ci.yml` runs on every push and pull request. It needs no Unity license. It runs `Scripts/check_repo.py`, which checks that:

- no Unity-generated folder (`Library/`, `Temp/`, `Logs/`, ...) is tracked;
- no tracked file is larger than 10 MB;
- every asset has its `.meta` file, and no `.meta` file is orphan or shares a GUID;
- the WebGL JavaScript plugins (`.jslib`) and the WebGL template scripts parse;
- the web app manifest is complete and its icons exist;
- every compiled library and font is in [THIRD_PARTY.md](THIRD_PARTY.md) with its SHA-256.

It also runs `Scripts/test_scripts.py`, the tests of the two scripts.

A Unity Personal license only works on the machine that activated it. The Unity steps therefore run locally with `Scripts/release-webgl.sh`:

1. Run the repository checks.
2. Run the EditMode and PlayMode tests.
3. Check the build scenes for missing scripts.
4. Build WebGL.
5. Publish the build to the `gh-pages` branch, then wait until GitHub Pages serves it.

A release stops when `Assets`, `Packages` or `ProjectSettings` has a file that is not in git, because Unity would build it.

The script starts only on AC power, unless you add `--allow-battery`. It stops the idle sleep of the Mac while it runs. A closed lid can still make the Mac sleep: then the end of the output says in which steps it slept, and for how long.

```bash
Scripts/release-webgl.sh --no-deploy   # steps 1-4 on any branch
Scripts/release-webgl.sh               # all steps; clean master that matches origin/master
```

Close the project in the Unity editor before you run the script. Logs, test results and the build go to `~/yafe-release/<commit>-<time>/`.
