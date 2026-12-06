# YAFE: Yet Another Fractal Explorer

This is my Final Degree Project made at Universitat de Barcelona for the Double degree in Mathematics and Computer Science!

This is an application that allows you to explore the fractals from Mandelbrot (and Multibrot) sets and Julia sets as well as some 3D fractals such as the Mandelbulb or some IFS fractals directly on a [website!](https://0xAdriaTorralba.github.io/YetAnotherFractalExplorer/)

In addition, you can find on [releases](https://github.com/0xAdriaTorralba/YetAnotherFractalExplorer/releases/latest) the binaries for MacOS (both compiled for Intel and Apple Silicon), Windows and Linux.

Might consider building and adapting this app to a mobile version (iOS and Android) if there are interest on something like that.

Find the Final Degree Project memory [here](http://diposit.ub.edu/dspace/handle/2445/178855)


### Differences between WebGL (Website) version and Desktop version

When I built this project (back in 2019), there was no support for threading on the CPU using WebGL, so the website version have the multithreading rendering on the CPU tab disabled, whereas the compiled desktop binaries have this feature enabled by default.

Unity claimed that they would be adding support for multithreading on WebGL compilations. Further research is needed.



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
- the WebGL JavaScript plugins (`.jslib`) parse.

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
