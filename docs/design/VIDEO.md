# Video

Local issue 27. The export panel makes a video of a zoom, or of a parameter that moves.

## What it makes

| Page | Motion | From, to |
|---|---|---|
| 2D GPU | Zoom | from the whole set (4 units high, or more when the view is far from the middle) to the view on the screen, also a deep one |
| 2D GPU | Julia constant | once around a circle that starts at the constant on the screen; small 0.01, medium 0.04, large 0.12 of radius |
| 3D, Mandelbulb | Power | from 2 to the power on the screen and back (to 8 when the screen has 2) |

The Julia constant and the power end where they start, so the video is a loop. The 2D CPU page and the other 3D fractals have
no video; the panel says so.

Length: 5, 10 or 20 seconds at 30 frames per second. Size: 1280 x 720, 1920 x 1080, and 3840 x 2160 on the desktop.

## Where it works

| Platform | Result | How |
|---|---|---|
| macOS, Windows, Linux app | a QuickTime movie (`.mov`, Motion JPEG), or a folder with numbered PNG images | written in C# (`VideoWriter.cs`) |
| iPhone, iPad app | an H.264 movie (`.mp4`) in Photos | `AVAssetWriter` of iOS (`YAFEVideo.mm`) |
| Browser | no video; the panel says it | see below |

There is no new library. Motion JPEG needs no codec from outside: each frame is a JPEG that Unity makes. The files are larger
than H.264. To make an H.264 file from the images:

    ffmpeg -framerate 30 -i frame_%05d.png -pix_fmt yuv420p video.mp4

**Browser.** A page can record its canvas (`MediaRecorder`), but that records in real time: a frame that takes longer than
1/30 second is late or lost, and the file type is not the same in each browser. An encoder with exact times (`WebCodecs`) gives
the compressed frames, not a file; the app would need its own MP4 writer and a second way for browsers without the encoder. So
the video is off there.

## How it works

Each frame is drawn from the value of its moment, not recorded from the screen (`VideoFrames.cs`). A slow view makes a slow
export, never a video that jerks. The app stays usable: the drawing takes about 30 ms between two frames of the app. The view
on the screen can change while the video runs; the video keeps the values of its start.

- **Zoom:** the size goes down by the same factor from frame to frame, with a soft start and end (`VideoPath.ZoomSize`). The
  centre stays at the centre of the last view, with all its digits. Each frame selects its own path of
  [the deep zoom](../deep-zoom/DESIGN.md): single, double-single or perturbation.
- **Four points per pixel** (2 x 2) on the desktop, and on the phone for a cheap 2D view: without it the fine detail flickers.
- Colour cycling stops at its value at the start.
- One export at a time, image or video. "Stop" deletes the unfinished file. A movie gets its name only when it is complete, so an older
  file with the same name stays until then. When that file cannot be replaced (a player has it open), the movie gets a free
  name. The colours are those of the start, also when a palette is changed or deleted while the video runs.
- **iPhone:** the app asks for Photos before it starts. If Photos does not take the video, the panel has a button to try
  again, until the next video is complete or the app closes. The drawing waits while the app is in the
  background. The header of `AVAssetWriter` says that writing can fail there: then the app says that the video was not
  saved. In the simulator, a few seconds on the home screen did not break the video; a real iPhone was not tried. The
  panel says to keep the app on the screen.
- When the desktop app closes during a video, the unfinished file is deleted. After a crash it stays (`.part`). On the
  iPhone an unfinished file goes away before the next video.
