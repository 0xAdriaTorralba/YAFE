# YAFE: Yet Another Fractal Explorer

This is my Final Degree Project made at Universitat de Barcelona for the Double degree in Mathematics and Computer Science!

YAFE lets you explore 2D and 3D fractals in the browser: **[www.0xadriatorralba.me/YAFE](https://www.0xadriatorralba.me/YAFE/)**.
You can install the website as an app on a phone or a computer. After the first visit, it also starts offline.

Find the Final Degree Project memory [here](http://diposit.ub.edu/dspace/handle/2445/178855).

## Features

### 2D fractals on the CPU
- Mandelbrot (Multibrot of any degree) and Julia sets, side by side. Click or tap the Mandelbrot set to pick the Julia seed.
- Families: Polynomial, Burning Ship, Tricorn (Mandelbar) and Celtic.
- Algorithms: escape time, the Henriksen algorithm (periodic orbits), and the Buddhabrot, Anti-Buddhabrot and Nebulabrot (orbit accumulation, with exposure and gamma).
- Multithreaded on desktop (threads) and on the web (Web Workers).
- Progressive render: a coarse image shows at once and becomes sharp in a few passes. The final image is the same as a one-pass render.

### 2D fractals on the GPU
- Polynomial, Burning Ship, Tricorn, Celtic, Phoenix and Newton, drawn by shaders.
- Deep zoom with double-single precision.
- Smooth colour modes, orbit traps, and palette offset, density and cycling.

### 3D fractals on the GPU
- Mandelbulb, Sierpinski, Menger Sponge, Mandelbox, Quaternion Julia and Kaleidoscopic IFS, drawn by ray marching.
- Soft shadows, ambient occlusion, fog and colour modes. The quality goes down while the camera moves and comes back when it stops.

### Tools
- **Share a view:** the address bar always holds a link to the current view. "Copy link to this view" copies it, or opens the share sheet on a phone.
- **Bookmarks:** save views with a picture, then rename, delete or open them. A gallery of famous places opens in one tap.
- **Palette editor:** make your own colour gradients. They apply on the CPU and the GPU pages. Import and export JSON, Fractint `.map` and Ultra Fractal gradients.
- **Export images:** Screen, 1080p, 4K and 8K (16K on desktop), rendered in tiles. PNG or JPG.

## Screenshots of the application

### Main page
![Imgur](https://i.imgur.com/ijVMPEv.png "Main Page")

### 2D Fractals rendered by CPU
![Imgur](https://i.imgur.com/tLp4bv7.png "2D CPU Page")

#### More options

![Imgur](https://i.imgur.com/rsTvUpa.png "More options")

![Imgur](https://i.imgur.com/xHV539g.png "Finding periodic orbits")

![Imgur](https://i.imgur.com/jnhjqG8.png "Henrisken Algorithm")


![Imgur](https://i.imgur.com/QvQONdu.png "Different Colormaps")

### 2D Fractals rendered by GPU
![Imgur](https://i.imgur.com/OW7UJKj.png "2D GPU Scene")

![Imgur](https://i.imgur.com/66Jp1xR.png "Multibrot sets")


### 3D Fractals rendered by GPU
![Imgur](https://i.imgur.com/SF5M0uC.png "3D GPU Scene")


![Imgur](https://i.imgur.com/j77vjOF.png "Mandelbulb")



![Imgur](https://i.imgur.com/ceEp2xM.png "Sierpiński Tetrahedron")



![Imgur](https://i.imgur.com/BFbSLAR.png "Menger Sponge")

## Development setup

Clone this repository and open the folder with Unity 2021.3.17f1 (the version in `ProjectSettings/ProjectVersion.txt`). Unity creates the `Library/` folder on the first import; it is not part of the repository.

The old `YAFE.unitypackage` export from 2023 is no longer in the repository. It is still in the Git history (commit `73880e3` and earlier).

## Checks and release

`.github/workflows/ci.yml` runs on every push and pull request. It needs no Unity license. It runs `Scripts/check_repo.py`, which checks that:

- no Unity-generated folder (`Library/`, `Temp/`, `Logs/`, ...) is tracked;
- no tracked file is larger than 10 MB;
- every asset has its `.meta` file, and no `.meta` file is orphan or shares a GUID;
- the WebGL JavaScript plugins (`.jslib`) and the WebGL template scripts parse;
- the web app manifest is complete and its icons exist.

A Unity Personal license only works on the machine that activated it. The Unity steps therefore run locally with `Scripts/release-webgl.sh`:

1. Run the repository checks.
2. Run the EditMode and PlayMode tests.
3. Check the build scenes for missing scripts.
4. Build WebGL.
5. Publish the build to the `gh-pages` branch, then wait until GitHub Pages serves it.

```bash
Scripts/release-webgl.sh --no-deploy   # steps 1-4 on any branch
Scripts/release-webgl.sh               # all steps; clean master that matches origin/master
```

Close the project in the Unity editor before you run the script. Logs, test results and the build go to `~/yafe-release/<commit>-<time>/`.
