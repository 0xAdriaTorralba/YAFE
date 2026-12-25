# Deep zoom with perturbation theory

Design of local issue #6. It was written before the code. The acceptance bar in section 9 was fixed before any
GPU result was seen: the thresholds, the views (all digits of the three points) and the iteration limits.
The reference orbit code and the shader path did not exist when section 9 was written.
Section 15 is the design of local issue #46 (Julia sets), with its own bar.

The first results changed the design one time: the deltas with one `float` failed the bar, so the deltas are
double-single numbers now. Sections 4 to 6 describe the method as it is. Section 12 has the results and the
history; the bar of section 9 is as it was written.

## 1. Goal

- The 2D GPU page shows the Mandelbrot set at a view width of 1e-30 without large pixels.
- Glitches are found and corrected (rebasing).
- Saved coordinates, links and bookmarks keep the precision. The links and bookmarks that exist stay valid.
- The normal zoom is not slower.

## 2. State before this work

- The camera keeps the view (centre and width) in `double`. The smallest width is 1e-13.
- The shader has two paths: `float` (width >= 1e-3) and double-single (`_DEEP_ZOOM`, about 48 bits).
- Double-single resolves about 3.5e-15 near |c| = 1. A view of 800 pixels shows large pixels below a width of
  about 1e-11.
- A link holds the centre as a `double` (17 digits).

## 3. Method

A pixel is c = C + dc. C is one reference point for the whole image. The reference orbit Z(n+1) = Z(n)^2 + C is
calculated one time with many digits. The orbit of the pixel is z(n) = Z(n) + d(n), with

    d(n+1) = 2 Z(n) d(n) + d(n)^2 + dc,    d(0) = 0.

The deltas d are small numbers, so two `float` values hold each of them (section 5). Only the reference orbit
needs many digits.

## 4. Reference orbit on the CPU

- Number type: binary fixed point, 7 words of 32 bits. One word is the integer part, six are the fraction
  (192 bits, 57 decimal digits). Pure C#, no allocation in the orbit loop. It runs on WebGL (no threads needed).
- Precision needed at a width of 1e-32: 107 bits for the position plus the bits of the pixel grid. 192 bits leave
  more than 60 guard bits.
- The reference point is the view centre when the orbit is calculated. The orbit ends at the iteration limit N of
  the page, or when |Z|^2 > 65536. The orbit goes to the GPU in an RGBA float texture (2048 texels for each
  row). A texel holds one value: for each of Re Z and Im Z the nearest `float` and the rest after it (a second
  `float`), about 48 bits together.
- The end test looks at |Re Z| and |Im Z| first (256 or more is an end). Only then it forms the squares, so
  no square is above 65536 and the 32 integer bits are sufficient. The last value of the orbit (the escaped
  one, up to 65538) is stored and never squared.
- The same orbit is used while the view centre is less than 2 view widths from the reference point and the
  orbit is long enough: it ended with |Z| > 256, or it was calculated for N iterations or more. The shader gets
  the offset (centre - reference point); the offset is calculated with many digits and then rounded to a
  `double`.
- The settings object of a view owns its orbit. A copy of the settings (an export) gets its own orbit, and the
  owner destroys the texture when the view goes away.
- Cost: 3 multiplications of 224 bits for each iteration. Estimate: 1 to 3 ms for 10 000 iterations. The orbit is
  calculated in the same frame (no background work). The time is measured (section 12).

## 5. Deltas on the GPU and the exponent range

At a width of 1e-30 a pixel offset is about 1e-33 and its square is 1e-66. A `float` holds values from 1.2e-38
(2^-126) to 3.4e38 (just below 2^128). The deltas at 1e-30 are near the low limit, and their squares are below
it.

The shader therefore keeps the delta in a unit U that follows the view:

    d = U * s,    U = 2^(floor(log2(width)) + 24)        (a power of two: the scaling is exact)
    s(n+1) = (2 Z(n) + d(n)) s(n) + dc / U,    d(n) = U s(n)

- `dc / U` is about 2^-24 times the pixel position in the view: a normal `float`.
- `s`, `Z` and `dc / U` are double-single numbers: two `float` values for each of the real and the imaginary
  part, about 48 bits (see Precision below). The sums and products are those of `YAFEDoubleSingle.cginc`. The
  loop splits each factor one time for its two products, and its sums have one error-free step: their error
  is 2^-48 of the larger operand, which the products have already.
- No square of a small number is formed, and no square of `s` (s^2 is above the `float` range when |d| > 2^-12
  at a width of 1e-30). The shader forms the delta d = U s first, then the sum 2 Z + d, then one product with s.
- Order of operations. Metal changes the order of `float` operations (see `YAFEDoubleSingle.cginc`). From
  `(2 Z + d) s` a compiler gets s^2 only if it multiplies out the sum, and d goes through the bit-cast barrier
  of the double-single code (`ds_opaque`), so the compiler cannot see that d is U s.
- Before each iteration |d| <= |z| (see rebasing) and |z| <= 150 (largest escape threshold of the page).
  The largest value is s = (2 * 256 * 212 + 2 * 150^2) / U, about 2^17.2 / U.
- At the smallest width of 1e-32, U = 2^-83: s stays below 2^101. The smallest pixel offset is half a pixel of
  the widest export (16 384 pixels): 1e-32 / 32 768 = 3.1e-37 = 2^-121.3. Both are inside the `float` range.
  The limit of this method is a width of about 1e-33.
- The double-single product multiplies a `float` by 4097 (2^12 + 1) to split it: s * 4097 stays below 2^113.
  The low part of d = U s is below the `float` range when |d| < 2^-102. That has no effect: the term (2 Z + d) s
  is then below 2^-48 of dc / U, or 2 Z is so much larger than d that the lost part is below 2^-48 of the sum.
- The smallest view width of the page is 1e-32 where the perturbation path is available, and 1e-13 elsewhere.
- A deeper zoom needs an exponent that changes during the iteration (floating exponent). That is not part of
  this work.

Precision. A rounding error of a delta is the same as a move of the pixel by `error * view width`.

- First design: one `float` for each part of a delta (24 bits). With n iterations the move is between
  sqrt(n) * 6e-8 and n * 6e-8 view widths: 0.005 to 0.5 pixels of an 800 pixel view at n = 10 000. The bar of
  section 9 was written with this model: it allows 1 % of the pixels to get the count of the neighbour band.
  This design failed the bar at point 2 (section 12). There the set is chaotic far below the size of a
  pixel: when the pixels move by 7e-8 of the view width or less, 2.25 % of them get another iteration count.
- Design now: double-single deltas (about 48 bits, a rounding error of 4e-15). By the same model the move is
  between sqrt(n) * 4e-15 and n * 4e-15 view widths: 4e-11 view widths or less at n = 10 000.
- The position of a pixel has the same need. The texture coordinate of a pixel is a `float`: its last bit is
  6e-8 of the view. When the size of the render target is known (the tiled export, the bar and the tests), the
  shader calculates the pixel offset from the index of the pixel: (index + 0.5 - size / 2) * step + offset,
  with a double-single step and offset. The screen does not give the shader its size in pixels, so it uses
  the texture coordinate (see "What the bar does not cover").

## 6. Glitches and rebasing

A glitch occurs when the orbit of the pixel comes much nearer to 0 than the reference orbit: z = Z + d cancels
and the delta loses its digits. The shader finds that condition and corrects it in the same pass
(rebasing):

    after each iteration:  if max(|z.x|, |z.y|) < max(|d.x|, |d.y|)  or  the reference orbit has ended:
                               d = z  and the reference index goes back to 0     (Z(0) = 0, so z = Z(0) + d)

- The test uses the largest component, not the sum of squares: the squares of small numbers are 0 in a `float`.
  It uses the high parts only. The new delta z = Z + d is a double-single sum of all four parts.
- After a rebase by the first condition the delta is smaller than before, so the precision does not get worse.
- The reference orbit can end early (the centre escapes). A pixel that needs more iterations starts again at
  Z(0). There the new delta (z) can be larger than the old one, but not by much: the last reference value has
  |Z| > 256, so its largest component is above 256 / sqrt(2) = 181. The pixel has |z| <= 150, so a component
  of the old delta was already larger than 31.
- For an escape radius of 90 or less the first condition is always true at the last reference value (a
  component of the delta is above 181 - 90, and no component of z is). So the second condition changes
  nothing there: it is a safety net for the radii from 91 to 150, where a pixel can be at the end of the
  orbit with a delta that is smaller than z. Without it the shader would read after the last value.
- The escape test uses the high parts of Z and d only. Its error is 2^-24 of the larger of |Z| and |d|.
- The test is done with z / U and d / U (scaled values), so a very small delta cannot go below the `float` range.
- No second reference point and no second render pass are necessary.

## 7. When each path is used

| Deep zoom mode | width >= 1e-3 | 1e-9 <= width < 1e-3 | width < 1e-9 |
|---|---|---|---|
| Auto | `float` | double-single | perturbation |
| On | double-single | double-single | perturbation |
| Off | `float` | `float` | `float` |

- Perturbation is available for: family Polynomial, degree 2, escape algorithm, Mandelbrot plane, and a device
  with float textures. In all other cases the path of today stays (double-single, smallest width 1e-13).
- The `float` and double-single shader variants do not change. The perturbation path is a new variant
  (`_PERTURB`).
- Step 2, only if step 1 is clean: Julia sets of the same family. They need two reference orbits (the orbit of the
  view centre, and the orbit of 0 for rebasing). Burning Ship, Tricorn, Celtic, higher degrees, Phoenix and
  Newton are not part of this work.
- Step 2 was done later (local issue 46): section 15. Since then the conditions above hold for the Julia
  plane too, with two more conditions for the seed and the view centre.

## 8. View state, links and bookmarks

- The camera of a GPU view keeps an origin with many digits (`DeepNumber`) and its position as a `double`
  offset from it: centre = origin - position. A view that is 1e-9 wide or wider has no origin (the origin is
  0), and all values are the values of before. A smaller view gets an origin (`GestureMath.Anchor`). When
  the offset is above 2048 half sizes of the view, the centre becomes the new origin. So the last bit of the
  offset is below 1e-12 of the size of the view.
- Gestures calculate in `double` relative to the origin (a pan or a zoom step is a small number). The window
  of a gesture (`ViewWindow`) carries the origin.
- The shader paths. The perturbation path gets the origin with all its digits (for the reference orbit and
  for the offset of the view centre from it). The `float` and double-single paths get the centre rounded to
  a `double`, as before.
- The smallest view width is 1e-32 where the perturbation path is available (section 7) and 1e-13 elsewhere.
  The camera and the gestures use the same limit (`FractalShaderSetup.MinViewSize`). The link decoder has
  its own constant for the smallest `mz` of the GPU page (`ViewLink.MinGpuZoom`, 1e-32; a test compares it
  with the limit of the page), and the page limits the value again for the fractal that it shows. A change
  of the fractal (family, degree, algorithm) at a depth that the new fractal cannot draw moves the view back
  to 1e-13.
- A link writes `mx` and `my` of a deep Mandelbrot view of the GPU page as decimal numbers with the digits
  that the view needs: so many fraction digits that the rounding moves the view by 1e-7 of its size or less,
  and 18 at least (width 1e-30: 37 digits). The zeros at the end are written: the number of digits says that
  the text is a number with many digits. The key names and `v=1` do not change.
- A part of the centre that is near zero (a view near an axis) has zeros at the start of its text, and those
  are not digits of the number. The link then writes more fraction digits (56 at most), so that the text has
  18 significant digits and the decoder reads all of them. With these rules the text of a link does not
  change when it is read and written again. One exception: a part below 1e-39 cannot get 18 digits. The
  decoder reads it as a `double` (the view moves by less than 1e-20 of its size), and the text of that part
  can change one time.
- A link that has only a part of the view (typed by hand: `mz` without `mx` and `my`) changes only that part.
  The other parts of a deep view keep their digits.
- A link of before has 17 significant digits at most in each number (the round-trip format of a `double`)
  and decodes to the same values as before. The decoder reads a number with all its digits only when the
  text has more than 17 significant digits, only for `mx` and `my`, and only for the GPU page.
- The decoder of before read each number as a `double`, so an older version of the app rounds the numbers
  of a new link and stops at its own smallest view. This is from the code; no old build was run.
- Bookmarks store the link text, so they keep the digits with no change of their file format.
- The tiled export uses the same reference orbit for all tiles; each tile gets its offset from the reference
  point.
- The CPU page is not changed. The Julia view and the fractals without the perturbation path have the same
  camera code, so their camera also keeps an origin below a width of 1e-9. They draw the centre rounded to a
  `double`, and their smallest view is the one of before (1e-13). The link of the Julia view had that
  `double`. (Correction of 2026-12-23: this point said the same of all these links. The link of the
  Mandelbrot view has the digits of the camera origin for each family: `ViewLinkController.ReadGpuViews`
  writes them when the camera has an origin.)
  Since section 15 the Julia view of the Mandelbrot family has the perturbation path and the smallest view
  of 1e-32, and the link of the Julia view has the digits too.
- The iteration limit of the page is in section 13.
- Tests: `GestureMathOriginTests`, `ViewLinkDeepTests` (EditMode), and `DeepViewPlayModeTests`, which opens
  a link with 45 digits at 1e-30 on the page, reads the link of the page, moves the view with the gesture
  code and checks the limits. With smooth movement on, it also follows the drawn view frame by frame while
  the origin changes, disappears and appears. The picture of the page at 1e-30 was read by eye; it is not
  compared pixel by pixel (the bar of section 9 does that for the shader).

## 9. Acceptance bar (fixed before the results)

### Views

Mandelbrot plane. Three points, each at view widths of 1e-15, 1e-20 and 1e-30 (9 views, 512 x 512 pixels).
Two more views cover the limits of the claims:

- the smallest width of the page: point 2 at a width of 1e-32 (512 x 512);
- the tiled render: point 1 at a width of 1e-30, 1024 x 1024 pixels in 4 tiles of 512 x 512, with one
  reference orbit for all tiles.

Each of the 11 views is tested with the escape radius 2 and with the escape radius 32: 22 images.

The points. `Scripts/deepzoom/points.py` finds them with decimal arithmetic only (Newton's method from fixed
start values; no GPU, no app code). It comes with pull request 2, before the shader. These are its results;
they are the view centres, with all their digits:

| # | Point | x | y | N |
|---|---|---|---|---|
| 1 | minibrot | `0.00000000000000056548912000782927956224304468` | `1.000000000000000466324773730014453453107488357` | 2000 |
| 2 | seahorse | `-0.776610592599701856564039502552994749328170321` | `0.134608961675028166056737270233057809541187496` | 5000 |
| 3 | spiral | `-0.101096363845622161025785445738312565463805443` | `0.956286510809141500771096057730147435809833337` | 500 |

1. A small copy of the set (period 42, 4.2e-31 wide) near the Misiurewicz point c = i. This is the classic
   place for glitches. The centre is not the nucleus of the copy: it is the point -0.75 + 0.45i in the
   coordinates of the copy, which is outside the copy. So the reference orbit escapes (the first |Z| > 256
   is Z(534); the iteration count of the centre is 532 for the radius 32) and the pixels in the copy do not:
   5.3 % of the pixels of the 1e-30 view do not escape.
2. A Misiurewicz point in Seahorse Valley (preperiod 23, period 2), found by Newton's method from
   -0.77568377 + 0.13646737i. The dynamics are slow (the distance to the reference orbit grows by 4.3 % in two
   iterations), so the pixels of the 1e-30 view need 2982 to 3700 iterations: the test for rounding errors
   that add up. The centre has 45 digits, so it is not exactly the Misiurewicz point, and its orbit escapes
   too: the first |Z| > 256 is Z(4638). That is before N = 5000, but after the last pixel of the 1e-30 view
   (3700) and of the 1e-32 view (about 3920 by the growth rate). If the digits or N change, check this again.
3. The branch point of the top spiral (a Misiurewicz point with preperiod 4 and period 1), moved by
   (0.31, 0.17) widths of the 1e-30 view. The reference orbit escapes inside the range of the iteration
   counts of the pixels (244 to 326): the first |Z| > 256 is Z(264), and the iteration count of the centre
   is 262 for the radius 32. About 5 % of the pixels of the 1e-30 view (4.6 % with the radius 2, 6.3 % with
   the radius 32) need more iterations than the reference orbit has, and they go on from Z(0). The 1e-15
   and 1e-20 views have no such pixels. With the radii of the bar (2 and 32) the first condition of section
   6 does that work at the last reference value. The second condition ("the reference orbit has ended")
   never acts on its own in the 22 images: the bar does not measure it.

The iteration limit N of a point is the smallest of 500, 1000, 2000, 3000, 5000, 10 000 for which at least
99.5 % of the pixels that escape (radius 32) in 10 000 iterations at 1e-30 escape in N iterations. The
reference program gave the 99.5 % points 1442, 3263 and 282.

### Reference

A separate program in C with GMP integers (`Scripts/deepzoom/reference.c`, 256 bit fixed point) calculates
z = z^2 + c for the centre of each pixel and counts the iterations before |z| > radius. It shares no code with
the app. A second script in Python integers, with another number of bits, checks 1000 random pixels of each
image against it.

### Measures

A GPU image passes when all of these are true:

| # | Measure | Threshold |
|---|---|---|
| 1a | Of the pixels that escape in the reference: pixels with the same iteration count on the GPU | >= 99.0 % |
| 1b | Of the pixels that do not escape in the reference: pixels that do not escape on the GPU | >= 99.0 % |
| 2 | Largest 4-connected group of pixels with another result (a glitch is such a group) | <= 32 pixels |
| 3 | Large pixels: horizontal pairs of escaped neighbours whose final z is bit-identical | <= 0.1 % of the pairs |

- Measure 1b applies when the reference has pixels that do not escape. The pixels that do not escape cannot
  make measure 1a better.
- Measure 2 has no exception. If a group is larger than 32 pixels the image fails, also when the cause is not
  a glitch but a band edge that the rounding of section 5 moved. Then the method must get more precise.
- The tiled view has one more condition: the 4 tiles together give the same image as the reference of the
  whole 1024 x 1024 view (the measures are taken on the joined image, so a seam is a group of measure 2).

The work passes when the 22 images pass. If an image fails, the code changes, not the thresholds and not the
views.

### What the bar does not cover

- The bar is measured in the Unity editor on the development Mac (Metal). WebGL and iOS compile the same
  shader source, but they are not measured. A deep view of a local WebGL build is checked by eye after pull
  request 3 if such a build is possible; the report says if it was not.
  Two things that the source shows for these targets, not measured:
  the orbit texture has a full precision sampler (`sampler2D_float`), because on GLSL ES and on Metal for
  mobile devices a plain `sampler2D` is a low precision sampler, and the loop needs the 24 bits of each channel;
  and the screen draws a deep view in one draw call (57 to 190 ms at 1e-30 on the development Mac, section
  12), which can take much longer on a phone or in a browser. The export draws small tiles; the screen does not.
- The second rebase condition (the end of the reference orbit) for escape radii from 91 to 150: see section
  6 and point 3. The largest radius of the bar is 32.
- A reference point that is not at the view centre (after a pan the page keeps the orbit while the centre is
  less than 2 view sizes from it). In 20 of the 22 images the reference point is the centre. Unity tests draw
  four views of the bar (64 x 64 pixels, the percent limits of the bar and a group limit of 4 pixels) with a
  reference point 1.5 and 1.2 view sizes away, and two views with the screen path.
- Views that need more than about 4000 iterations. The largest iteration count in the 22 images is about
  3700 (about 3900 at 1e-32). The error model of section 5 and the list of N go to 10 000; the bar does not
  measure that range. Section 13 has one more view, with counts from 8248 to 9974.
- Images wider than 1024 pixels. The pixels of a 16 384 pixel export are 16 times smaller than the pixels of
  the tiled view of the bar. The error of the deltas (section 5) is far below that size, but no reference
  was calculated for such an image. This is reported, not tested.
- The screen. The page draws with the texture coordinate, not with the pixel index (section 5), so a pixel
  can be about 1e-6 of the view (0.002 pixels of a 2000 pixel view) away from its exact place. The image has
  no large pixels and no glitches from that, but where the set is chaotic below that size (point 2) the
  count of a pixel is the count of a point that near, not of the exact centre. Two views of the bar have a
  Unity test with the screen path (64 x 64 pixels). The bar itself uses the export path.

The Unity tests keep a smaller copy of this check (64 x 64 pixels, reference counts stored in the repository),
so a later change cannot break it without a failed test.

## 10. Frame time

- Measure: time of a 1024 x 1024 draw with a synchronous read-back, median of 30 draws, in the editor in batch
  mode, on the same Mac, before (master) and after.
- Views: whole set (`float`, 500 iterations), Seahorse Valley at 1e-2 (`float`) and at 1e-6 (double-single).
- Bar: after <= before * 1.10 for each view (the Mac runs other builds; 10 % is the noise).
- Reported, without a bar: frame time of the perturbation path at 1e-15, 1e-20 and 1e-30, and the time of the
  reference orbit for N = 1000 and 10 000.
- How "before" and "after" are measured (decided after the first runs, before the comparison): two runs of the
  editor gave medians that differ by a factor of 2 for the same shader, so the shaders of master and of this
  work are measured in one run, in turn, 7 rounds. The number of a view is the median of its 7 medians.
  `FrameTimeBench` does this when `YAFE_BENCH_SHADER_B` names a copy of the shader of master.

## 11. Pull requests

1. This document and the fixed-point numbers (with decimal text conversion).
2. Reference orbit, shader path, export tiles, the reference program and the 22 images.
3. Camera origin, gestures, links, bookmarks, zoom limit.
4. Iteration limit of the GPU page (section 13).
5. Julia sets: not done in these pull requests; done later as local issue 46 (section 15). The condition was
   "if it is clean", and it is not a small addition:
   - The rebase of section 6 puts a pixel on the start of the reference orbit. For the Mandelbrot set that
     start is the critical point 0, so a pixel that comes near 0 gets its full precision back. The reference
     orbit of a Julia view starts at the view centre. A pixel that comes near 0 then needs a second reference
     orbit (the orbit of 0 for the seed): two orbits in the texture and one more rule in the shader.
   - The shader files change, so the bar of section 9 and the frame time of section 10 must run again.
   - The reference program calculates only the Mandelbrot set. A Julia view needs its own points and its own
     reference images before the work starts.
   - The links have no digits for the centre of the Julia view (`jx`, `jy`). The camera code has them.
   The other families need their own formulas for the deltas (Burning Ship and Celtic have an absolute
   value, Tricorn a conjugate, Phoenix a term from the step before; Newton is another iteration). They are
   not planned. These are notes for later work, not requirements.

## 12. Results

Measured in the Unity editor 6000.7.0f1 in batch mode on the development Mac (Apple M1 Max, Metal).

### The bar of section 9

`Scripts/deepzoom/bar.py compare` on the images that `DeepZoomBarImages` writes (512 x 512 pixels; the tiled
view 1024 x 1024 in 4 tiles). All 22 images pass.

| View | Radius | 1a % | 1b % | 2 (pixels) | 3 % |
|---|---|---|---|---|---|
| minibrot 1e-15, 1e-20 | 2 and 32 | 100.000 | (no such pixels) | 0 | 0 |
| minibrot 1e-30 | 2 and 32 | 100.000 | 100.000 | 0 | 0 |
| minibrot 1e-30, tiled | 2 and 32 | 100.000 | 100.000 | 0 | 0 |
| seahorse 1e-15 | 2 / 32 | 99.937 / 99.939 | (no such pixels) | 2 / 2 | 0 |
| seahorse 1e-20 | 2 / 32 | 99.931 / 99.929 | (no such pixels) | 2 / 1 | 0 |
| seahorse 1e-30 | 2 / 32 | 99.931 / 99.932 | (no such pixels) | 1 / 2 | 0 |
| seahorse 1e-32 | 2 / 32 | 99.913 / 99.915 | (no such pixels) | 2 / 2 | 0 |
| spiral 1e-15, 1e-20, 1e-30 | 2 and 32 | 100.000 | (no such pixels) | 0 or 1 | 0 |

- "100.000" for the spiral views is a rounded number: one image (1e-20, radius 2) has 1 pixel of 262 144 with
  another count.
- The table was measured two times with the same numbers. The last time was at commit 903edcc, with a clean
  worktree (blobs: `Escape2D.shader` b0571a6, `YAFE2DCommon.cginc` f32447f, `YAFEDoubleSingle.cginc` 88f29ba).
- The check of the reference (1000 random pixels of each view with Python integers and 320 bits): no difference.

### History of the bar

1. First design, one `float` for each part of a delta and of a reference value: the 14 images of points 1
   and 3 passed (measure 1a from 99.58 % to 99.996 %, largest group 7 pixels). The 8 images of point 2 failed:
   measure 1a was 84.4 % to 88.0 %, and the largest group was 87 to 173 pixels.
2. The reference values as two floats, the deltas as one: the 8 images failed (86.0 % to 90.9 %).
3. Cause. A test with the reference program only: the view of point 2 at 1e-30 was calculated again with a
   width larger by the factor 1 + e, which moves each pixel by e times its distance from the centre (0.7 e
   view widths or less). With e = 1e-7, 2.25 % of the pixels get another count; with e = 1e-5, 8.70 %; with
   e = 1e-3, 33 %. So a delta needs about 40 bits there, and a pixel must be drawn at its exact centre. The
   thresholds and the views did not change. The method got more precise: double-single deltas, reference
   values with two floats, and the pixel offset from the pixel index.
4. With these changes the 22 images passed. A cheaper loop (shared splits, sums with one error-free step)
   followed, and the bar was measured again: the table above.

### Frame time of the normal zoom (section 10)

1024 x 1024, median of 30 draws, 7 rounds with the shader of master ("before") and the shader of this work
("after") in turn.

| View | Before (ms) | After (ms) | After / before | Bar |
|---|---|---|---|---|
| whole set (`float`, 500 iterations) | 1.212 | 1.229 | 1.014 | <= 1.10 |
| Seahorse Valley 1e-2 (`float`) | 1.950 | 1.926 | 0.988 | <= 1.10 |
| Seahorse Valley 1e-6 (double-single) | 21.584 | 21.501 | 0.996 | <= 1.10 |

The `float` and double-single variants have the same loop source as before. The shader has more uniforms and
one more comparison for each pixel (the probe output of the tests), not for each iteration.

### Frame time of the deep zoom (no bar)

1024 x 1024, median of 30 draws, two rounds.

| View | N | Path | Frame (ms) |
|---|---|---|---|
| point 1, 1e-10 | 1000 | perturbation | 2.5 to 2.8 |
| point 1, 1e-10 (same picture) | 1000 | double-single | 2.0 to 2.4 |
| point 1, 1e-15 | 1000 | perturbation | 3.3 to 3.5 |
| point 1, 1e-20 | 1000 | perturbation | 4.9 to 5.1 |
| point 1, 1e-30 | 1000 | perturbation | 24 to 25 |
| point 1, 1e-30 | 2000 | perturbation | 33 |
| point 3, 1e-30 | 500 | perturbation | 16 |
| point 2, 1e-30 (no pixel escapes in 1000) | 1000 | perturbation | 57 to 58 |
| point 2, 1e-30 | 5000 | perturbation | 182 to 190 |

- For the one picture that was drawn with the two paths (point 1 at 1e-10, N = 1000, two rounds) the
  perturbation path cost about 1.2 times the double-single path. The time of a deep view comes from its
  iteration counts: the pixels of a deeper view need more iterations.
- Reference orbit, calculation and upload: 0.5 ms for 1000 iterations, 4.8 ms for 10 000 (median of 7).
- Not done: a method that skips iterations (series approximation, bilinear approximation). With it a deep
  frame would cost less; it is a separate piece of work.

## 13. Iterations of the GPU page (pull request 4)

### Why and what

- The page limited the iterations to 1000. In the 1e-30 view of point 2, each pixel escapes between iteration
  2980 and iteration 3698 (the reference of section 9, radius 2). With 1000 iterations that view is one colour.
- The GPU page now takes 10 to 10 000 iterations. The start value (100) does not change. The CPU page keeps
  10 to 1000: its calculation time grows with the iterations, and it has no deep views.
- 10 000 is the limit that the link key `it` had before this work (each page limits the value of a link to
  its own range, as before), the largest N of the list of section 9, and the size for which the reference
  orbit was measured (section 12).
- The slider of the iterations on the GPU page has a logarithmic track: each factor of 10 has one third of
  the track. On a linear track, the values 10 to 1000 are one tenth of the track. The value field of the row
  takes a typed value, as before.

### One more measurement, for high counts (fixed before its result)

The bar of section 9 does not change. Its largest count is about 3900 (section 9, "What the bar does not
cover"). A limit of 10 000 lets a view have counts above that, so one more view is measured. This text was
written and committed before the GPU image of the view was made: its first commit has the time 23:09:33 of
22 December 2026, and the files of the GPU image have the time 23:31:12. That first commit (28a4a7e) is not in
the repository on GitHub, because the branch was made again on master at 23:37. The commit of this text in the
pull request (5476c78) keeps 23:09:33 as its author date; its commit date is later than the image.

- Point 4, `valley`: a Misiurewicz point in Seahorse Valley, nearer to the cusp at -0.75 than point 2
  (preperiod 39, period 2). `Scripts/deepzoom/points.py` calculates it.
  x = `-0.761845310962800517750111210526890637684447309`,
  y = `0.087562212010009698615732278380133032325322002`.
  It was selected with the reference arithmetic only: 60 random pixels of its 1e-30 view escape between
  iteration 8270 and iteration 8694.
- View `valley_1e-30`: width 1e-30, 512 x 512 pixels, N = 10 000, the radius 2 and the radius 32 (2 images).
  The reference point is the view centre, and its orbit does not escape.
- Reference, measures and limits: those of section 9 (1a >= 99.0 %, 1b >= 99.0 %, largest wrong group
  <= 32 pixels, pairs with the same z <= 0.1 %).
- If one of the 2 images fails and no correction is found, the limit of the page is 5000 (the largest N
  that the bar measured), and the result is written here.

### Result of that measurement

The 2 images pass. Shader files: the same as for the bar (section 12).

| View | Radius | Escaped | Not escaped | 1a (%) | 1b (%) | 2 (pixels) | 3 (%) | Result |
|---|---|---|---|---|---|---|---|---|
| valley_1e-30 | 2 | 262 142 | 2 | 99.444 | 100.000 | 3 | 0.000 | pass |
| valley_1e-30 | 32 | 262 142 | 2 | 99.434 | 100.000 | 3 | 0.000 | pass |

- The counts of the reference are 8248 to 9971 (radius 2) and 8250 to 9974 (radius 32); the median is 8382
  (radius 2) and 8384 (radius 32). 2 pixels do not escape in 10 000 iterations.
- Measure 1a is nearer to its limit than in the bar (point 2 at 1e-30, with 2980 to 3698 iterations: 99.9 %).
  About 0.56 % of the pixels have a count that is not the count of the reference. They are single pixels and
  groups of 3 pixels at most, not areas.
- Measure 1a does not see how large a difference is. The differences of the wrong pixels, in iterations:

  | Image | Wrong pixels | 1 | 2 to 10 | 11 to 100 | 101 to 500 | More than 500 | Largest | No escape on the GPU |
  |---|---|---|---|---|---|---|---|---|
  | valley_1e-30, radius 2 | 1458 | 405 | 277 | 475 | 285 | 15 | 832 | 1 |
  | valley_1e-30, radius 32 | 1483 | 421 | 287 | 475 | 284 | 15 | 833 | 1 |
  | seahorse_1e-30, radius 2 (the bar) | 180 | 64 | 46 | 59 | 11 | 0 | 279 | 0 |
  | seahorse_1e-30, radius 32 (the bar) | 178 | 64 | 43 | 60 | 11 | 0 | 279 | 0 |

  So a wrong pixel of this view can be wrong by hundreds of iterations, more than in the bar.
- The check of the reference (1000 random pixels with Python integers and 320 bits): no difference.
- The Unity tests keep a copy of this check at 64 x 64 pixels
  (`PerturbationGpuTests.Image_WithHighCounts_HasTheCountsOfTheReference`).
- Not measured: a view where most pixels need 10 000 iterations and still escape, a reference orbit that
  escapes with counts this high, and other radii.

### Cost

- One draw of this view at 512 x 512 pixels with the read of the result: 146 ms (radius 2) and 160 ms
  (radius 32), one draw each. The reference orbit of 10 001 values: 6.4 ms (radius 2) and 5.4 ms (radius 32).
- The time of a frame grows with the pixels and with the iterations of each pixel, and the page draws its
  view for each frame. So a view with counts this high makes the page slow while it is on screen.
- A check in a browser: a local WebGL build of commit 7ed98f9 (no deploy), Chromium without a window (ANGLE
  on Metal, Apple M1 Max), a window of 1280 x 800 pixels, while other work loaded the computer. `uptime` gave a
  load average of 90.9 before and 88.8 after the frame measurement (read in the terminal, not kept in a file);
  the load of the other browser checks was not recorded. These numbers are not a benchmark.
  - The frame rate in the status line of the page, 4 s, 8 s and 12 s after the start, with the Mandelbrot view
    and the Julia view side by side: 13, 8 and 7 frames per second for the 1e-30 view of point 2 with 5000
    iterations; 8, 3 and 3 for `valley_1e-30` with 10 000 iterations. The Julia view (c = 0, a full disc) is
    drawn too, so these are the rates of the two views together. The readings at 4 s are from the start of the
    page. The Julia view moves to its final view after the start: it still moves in the pictures of 4 s and
    8 s, and for `valley_1e-30` also in the picture of 12 s (its disc is larger than in the final view). The
    pictures of 12 s have detail and no blocks, and the page still drew at 12 s.
  - Frames of `valley_1e-30`, measured in the page for 10 s (`requestAnimationFrame`):

    | Iterations | Views | Frames per second | Median frame (ms) | Longest frame (ms) |
    |---|---|---|---|---|
    | 10 000 | Mandelbrot and Julia | 3.1 | 333 | 417 |
    | 10 000 | Mandelbrot only | 2.2 | 517 | 550 |
    | 1000 (the limit of before) | Mandelbrot and Julia | 20.2 | 50 | 117 |
    | 1000 (the limit of before) | Mandelbrot only | 12.3 | 83 | 167 |

    The Mandelbrot view alone fills the window, about 2 times the pixels of the half window, so its rows are
    slower. With 1000 iterations no pixel of this view escapes and the picture is one colour: those rows give
    the cost of 1000 iterations for each pixel, not the cost of a picture with detail.
    The start page (the start value of the iterations is 100; no deep view): 60 frames per second, each frame
    17 ms. 60 is the frame limit of the browser.
  - The interface with `valley_1e-30` on screen: after a click on a layout button or on the button of the side
    panel, the page showed the change within 2.8 s to 4.8 s with 10 000 iterations and within 0.6 s with 1000
    iterations. One screenshot took 2.3 s and 0.4 s there, so the true times are shorter and not known more
    exactly. The page still answers; it is slow.
  - The first run of the start page ended with a closed browser, before the measurement. The cause is not
    known. The second run gave the frame numbers (two views, with the welcome card on screen). Its 2 clicks
    at the place of the layout buttons changed nothing (the welcome card covers them), so the start page has
    no click time for the layout, and it has no number for one view.
  - Nine pictures of the page were read (points 1, 2 and 3 at 1e-15, 1e-20 and 1e-30): detail, no blocks.
- A check of the iOS app in the simulator: the app of master e27cd74 builds for the simulator (Unity and
  `xcodebuild`) and runs on a new iPhone 16 simulator with iOS 27.3. It drew point 2 at 1e-15, 1e-20 and 1e-30
  with 5000 iterations, and `valley_1e-30` with 10 000 iterations: detail, no blocks, no crash report. The
  simulator draws with the GPU of the computer, so this check says nothing about the GPU of a phone. The load
  average of the computer was 60 to 790 during this check. With `valley_1e-30` and 10 000 iterations on screen
  (1179 x 2556 pixels), a drag of 1 s changed nothing in 17 s. After a drag of 5 s only the small Julia view
  changed (another seed); the Mandelbrot view did not move. With a view of 200 iterations the drag of 1 s
  moved the view. So a pan of the view with 10 000 iterations was not seen in the app. The frame time of the
  app was not measured.
- Not measured: a phone, a computer with a slower GPU, other browsers.
- The page saves the iterations for the next start, and a link sets them, as before; before, the page limited
  both to 1000. So a high value comes back at the next start, and the web page with its link in the address
  shows the same slow view again after a reload.
- The export draws in tiles. The tile of a deep view with more than 4000 iterations is 128 pixels (before:
  256). In the cost model of the tile sizes (pixels x iterations, and an iteration of a deep view counts as 4),
  one draw call then costs no more than the most costly draw call of before (`ExportGeometry.GpuTileSize`).
  An export with these tiles was not timed and not compared with a reference.
- The normal zoom: the shader files do not change, and the start value of the iterations (100) does not
  change. The measurements of section 12 hold.

## 14. The page draws a view only when it changes (pull request 6, local issue 47)

### Why

Section 13 measured it: the page draws each view for each frame. A deep view with 10 000 iterations makes a
frame of 333 ms to 517 ms in the browser, and the interface answers a click after seconds. The picture of a
view that does not change is the same for each frame, so most of that work gives nothing.

### What changes

- Each 2D GPU view (`FractalGPU`) keeps its picture in a texture, the view cache (`YAFE.GPU.ViewCache`). The
  image on the page shows that texture with a small shader (`YAFE/ViewCache`). The fractal shader runs only
  when the picture must change.
- The picture must change when one of these changes: a value of the view settings (centre, size, iterations,
  colours, seed, family and the others: `Fractal2DSettings.SameImage` compares all of them), the place or the
  size of the view on the screen in pixels, the visible part of the square view (`RawImage.uvRect`), the
  texture of the palette, or the time while the palette cycles (then each frame is a change).
- The cache has the pixels of the screen: its size is the view on the screen in whole pixels, and a texel
  centre is a pixel centre. So the complete picture is the picture that the fractal shader drew directly
  before. The canvas of the scene is "pixel perfect": the image draws the rectangle of
  `Graphic.GetPixelAdjustedRect`, not always the rectangle of its `RectTransform`, so the cache takes its
  pixels from that rectangle.
- The cache draws late in the frame (`FractalGPUFrame`, execution order 110), after the layout of the page has
  placed the views (`ResponsiveLayout`, 100). So a view that appears or changes its size has the picture of its
  new rectangle in the same frame. `FractalGPU` itself keeps its order: its `Start` must run before the scripts
  that read its values.
- A change draws a preview at once, in the same frame. The preview has as many pixels as the budget of one
  frame allows; the image stretches it over the view. When the budget allows all the pixels, the preview is
  the complete picture, and that is all: this is the normal zoom, one draw for each change as before.
- After 0.15 s without a change, the complete picture replaces a smaller preview. The cache draws it in strips
  of rows from the top, one strip for each frame, each within the budget. A new change stops the strips and
  draws a new preview.
- A strip is the draw of the whole picture, cut to the rows of the strip by a scissor rectangle. So each pixel
  gets the value that one draw of the whole picture gives. (The first version drew a smaller rectangle with
  its own texture coordinates. Those differ in the last bit of a float, and near the set that changes the
  colour of pixels: see the results.)
- While the palette cycles, a draw of the cache gets the phase of its frame as the palette offset (offset +
  time x speed, with `Time.timeSinceLevelLoad`), as the export does. The draws of the cache are not in the
  rendering of a camera, and the shader time `_Time` did not move in them in the tests of the editor.
- Memory: each active view keeps one texture of its size on the screen (4 bytes for each pixel), and one more
  of that size while a costly view shows a preview. A view that is not active keeps none (`OnDisable`).
- Each view has a budget: a number of cost units for one frame (`ViewCacheBudget`). One unit is one iteration
  of one pixel; an iteration of a deep view counts as 4 (the model of the export tiles). The budget learns from
  the frame times: it gets smaller when a frame with a draw is much longer than a frame without a draw, and it
  grows by 25 % for each fast frame while it limits a draw. The target is a frame of 33 ms. The smallest
  preview has 1/16 of the width and of the height.
- The frame times answer late: in the browser the page gets some frames ahead of the GPU, and then some long
  frames come together. So after a cut the budget waits 3 frames, and above 60 % of the value that was too
  large it grows by 4 % for each fast frame. (The first version had one budget for all views and none of these
  two rules. A trace in the browser showed four cuts for one queue, from 3.1e9 to 4.6e7 units, and a budget of
  5.7e9 units that the cheap Julia view had learnt at the start of a drag of the deep view.)
- When the two views draw in the same frame, a view with less than 10 % of the units of that frame gets no cut
  for it: the other view made the frame long. A view that is hidden keeps its budget.
- `CameraMovementController` now stops its smooth movement when the view is within 1e-4 of the view size of
  its target (0.1 pixel of a view of 1024 pixels). Before, the smooth movement changed the view by smaller
  and smaller amounts for many seconds, so the view was never at rest.
- The shader files of the fractals do not change. The export, the links and the bookmarks do not use the
  cache: they draw as before.
- `FractalGPU.UseViewCache = false` gives the direct drawing of before. The view also uses it when it cannot
  make the cache (no shader, no render texture, a view that is not a rectangle parallel to the screen).

### What the user sees

- A view at rest costs no fractal draw. The interface and the other view answer at the speed of the page.
- During a gesture on a costly view the picture has less resolution. It becomes complete from the top to the
  bottom after the gesture.
- A cheap view (the normal zoom) is complete in each frame, as before.
- With palette cycling on, a costly view stays at the resolution of the preview: each frame is a change.
- A device that needs more than about 42 ms for a frame with the draw of a view (16.7 ms for the page, and
  1.5 times that for the draw) gets a smaller budget. So a slow device can also show a preview of a normal
  view during a gesture, and the complete picture after it.

### Bars (fixed before the results)

1. Same picture, in the editor: the complete picture of the cache against one direct draw of the same view
   with the same size. Views: whole set (`float`), a view of 1e-6 (double-single), `valley_1e-30`
   (perturbation). For each view, one time with a budget for the whole picture and one time with a small
   budget (preview, then strips). Bar: at least 99.0 % of the pixels are equal within 2/255 in each channel.
   (The strips and the direct draw give texture coordinates that can differ in the last bit of a float.)
2. No draw at rest, in the editor: 30 frames after the picture is complete, the number of fractal draws of the
   view is the same. A change of the centre, the size, the iterations, the palette, the seed or the visible
   part gives a new draw. `SameImage` is false for a change of each public field of the settings.
3. Response on the Mac (issue 47): the local WebGL build in Chromium without a window (ANGLE on Metal, Apple
   M1 Max), 1280 x 800 pixels, `valley_1e-30` with 10 000 iterations, the picture complete and at rest.
   - Frames for 10 s at rest (`requestAnimationFrame`): median frame <= 20 ms, longest frame <= 200 ms.
     (Before: 333 ms and 517 ms.)
   - A click on a layout button, and a drag of 1 s on the Mandelbrot view: the time from the input to the end
     of the first screenshot that shows another picture is <= 0.2 s. Screenshots follow one another without a
     pause; one screenshot takes time, so this number can only be larger than the true time. The pictures are
     compared by region (the Mandelbrot view), not by the hash of the file.
   - During the drag: median frame <= 50 ms, longest frame <= 200 ms.
   - 5 s after the drag the picture is at rest (two screenshots 2 s apart are equal in the region of the
     view), and I read it: detail, no blocks.
4. The normal zoom is not slower:
   - Section 10 again (the shader files do not change): after <= before x 1.10.
   - In the browser, the start page: frames at rest and during a drag of 1 s, with the build of before
     (7ed98f9) and the build of this work in turn. Bar: median frame of this work <= median frame of before
     x 1.10, or <= 17.5 ms (the frame limit of the browser is 16.7 ms).
5. Section 9 again: the 22 images pass with the same thresholds.
6. The iOS app in the simulator (no bar of the issue; the check that failed in section 13): with
   `valley_1e-30` and 10 000 iterations on screen, a drag of 1 s changes the region of the Mandelbrot view in a
   screenshot that is taken within 3 s after the drag.

### Results

Apple M1 Max. The Mac also ran other builds during the measurements.

1. Same picture: pass. The three views have 100.000 % of equal pixels, in one draw and in strips. With the first
   version of the strips (their own texture coordinates) `valley_1e-30` had 97.369 %, below the bar. On the
   page, the screen with the cache and the screen with the direct drawing have 99.785 % of equal pixels.
2. No draw at rest: pass (`ViewCacheTests`, `ViewCachePlayModeTests`).
3. Response in the browser, `valley_1e-30` with 10 000 iterations: pass.

   | Measure | Before (7ed98f9) | This work | Bar |
   | --- | --- | --- | --- |
   | At rest, median frame | 316.6 ms | 16.7 ms | <= 20 ms |
   | At rest, longest frame | 666.6 ms | 16.8 ms | <= 200 ms |
   | Click on "Mandelbrot" | 2880 ms | 87 ms | <= 200 ms |
   | Click on "Both" | 3002 ms | 83 ms | <= 200 ms |
   | Drag: first other picture | none in 15 s | 191 ms | <= 200 ms |
   | During a drag, median frame | 266.7 ms | 16.7 ms | <= 50 ms |
   | During a drag, longest frame | 350.0 ms | 66.7 ms | <= 200 ms |

   The time of the drag includes the screenshots: one takes about 69 ms, and the second one showed the change.
   5 s after the drag the picture is at rest, with its detail and without blocks.
   Limit: at the end of a drag of this view the preview has blocks of 8 to 10 pixels. The rules for late frame
   times made the drags smoother (longest frame of four drags: 67 ms; 150 ms before those rules), but not
   sharper.
4. Normal zoom: pass. Section 10 again, 7 rounds, the shader of before this work on deep zoom (4c2d8ec) and the
   shader of now in turn: whole set 1.147 and 1.113 ms, 1e-2 1.880 and 1.899 ms, 1e-6 21.689 and 21.697 ms. In
   the browser, the start view has a median frame of 16.7 ms at rest and during a drag, before and after. (The
   check opens a link to the start view, because the welcome card covers the view of a page without a link.)
5. Section 9 again: 22 of 22 images pass.
6. iOS simulator (iPhone 18 Pro, iOS 27.3, Release, the GPU of the Mac): pass. A screenshot that ended 0.8 s
   after the drag command shows the moved view, with the first strips on the preview: 99.9 % of the pixels of
   the region are other pixels. 6 s later the picture is complete, and it does not change after that. Before,
   the same drag changed nothing in 17 s (section 13).

Not measured: a real phone, a slower GPU, other browsers.

Not planned here: a method that skips iterations (series or bilinear approximation). It has its own issue.

## 15. Julia sets (local issue 46)

This section was written before the code of the Julia path. When the bar below was fixed, these things
existed: the reference program with a mode for Julia sets, the script of the points, and a model of the shader
loop in C (`Scripts/deepzoom/shader_model.c`). The app had no code for this path, and no GPU result existed.
The results of the model were seen before the bar was fixed. They are in this section, and one of them
changed the bar (see "Marked pixels").

### Method

All the pixels of a Julia view have the same c (the seed). A pixel is a start value: z(0) = P + d(0). P is the
reference point: the view centre when the orbit is calculated. The reference orbit is Z(0) = P,
Z(n+1) = Z(n)^2 + c, and the orbit of the pixel is z(n) = Z(n) + d(n) with

    d(n+1) = (2 Z(n) + d(n)) d(n),    d(0) = pixel - P.

There is no added term: the pixel and the reference point have the same c. In the unit of section 5:

    s(n+1) = (2 Z(n) + U s(n)) s(n),    s(0) = (pixel - P) / U.

This is the loop of section 5 without `+ dc / U`. The start value of s is the offset of the pixel, which
`ds_perturbOffset` gives today.

### Two reference orbits

The rebase of section 6 puts a pixel on the start of the reference orbit, and it needs Z(0) = 0 there. The
orbit of a Julia view starts at the view centre. So the texture holds two orbits:

| Orbit | Start | Place in the texture | Changes with |
|---|---|---|---|
| A, the orbit of the critical point | 0 (then c, c^2 + c, ...) | from texel 0 | the seed and N |
| B, the orbit of the reference point | P | after orbit A | the seed, N and the view |

- Orbit A is the reference orbit of the Mandelbrot path for the point c. The same code calculates it.
- A pixel starts on orbit B. After each iteration the shader does the test of section 6:

      if max(|z.x|, |z.y|) < max(|d.x|, |d.y|)  or  the orbit of the pixel has ended:
          d = z  and the pixel goes to index 0 of orbit A        (Z(0) = 0, so z = Z(0) + d)

- After its first rebase a pixel has the state of the Mandelbrot loop: a delta from the orbit of 0. It does
  not go back to orbit B.
- The rule is exact: z = Z + d holds for each orbit with the same c, and a rebase changes only the orbit that
  the pixel is compared with. After a rebase by the first condition the delta is smaller than before.
- An orbit ends at N or when |Z| > 256 (section 4). Orbit B can end early (the centre escapes) and orbit A
  too (0 escapes, when the seed is outside the Mandelbrot set). At the last value the argument of section 6
  holds: the first condition is true for an escape radius of 90 or less, and the second condition is the
  safety net for the radii from 91 to 150.
- Orbit A is calculated again only when the seed or N changes. Orbit B follows the rule of section 4 (the
  same orbit while the view centre is less than 2 view widths from the reference point).

### What is used again and what is new

| Used again, no change | New |
|---|---|
| The fixed-point numbers and the orbit loop with its end test (section 4) | `DeepOrbit.Julia`: the same loop with a start value |
| The orbit texture and `yafe_refOrbit` | Two orbits in one texture; a uniform with the first and the last index of orbit B |
| The double-single sums and products of the loop, the bit-cast barrier | A shader block for `_PERTURB` with `_JULIA`. The block of the Mandelbrot plane stays as it is, character for character |
| The pixel offset from the pixel index (`ds_perturbOffset`) | |
| The rebase test of section 6 | The rebase goes to orbit A |
| The tiled export: one orbit for all tiles, an offset for each tile | |
| The camera origin with many digits (the Julia view has it already, section 8) | The page draws the Julia view from that origin |
| The digits of `mx` and `my` in a link | The same digits for `jx` and `jy`; smallest `jz` 1e-32 |
| The reference program, the bar script and its measures | A mode for Julia sets; marks (see "Marked pixels") |

No new shader keyword: `_PERTURB` and `_JULIA` exist, and the page did not use them together.

### Unit

U = 2^-83 for all view widths. That is the unit of the Mandelbrot path at its smallest width.

- A delta of a Julia view has no added term, so it can get smaller without limit: a pixel in the interior
  comes nearer to the orbit of 0 in each turn of the attracting cycle, and a fold (see "Limits") squares the
  delta. A smaller U gives a larger s, so the smallest U gives the most room above the low limit of a `float`.
- The high limit is that of section 5: s stays below 2^17.2 / U = 2^100.2, and s * 4097 below 2^113. The model
  measured 2^93.1 or less for the radius 32 and 2^98.5 or less for the radius 150 (3 widths, 2 seeds).
- A delta that goes below the `float` range becomes 0. Then the pixel has the orbit of its reference orbit.
  That is the right result for a pixel that goes to an attracting cycle together with the orbit of 0.

### Glitches: how the shader finds and corrects them

The test and the correction are those of section 6, with orbit A as the orbit to go to. The cases:

1. The pixel comes nearer to 0 than its reference orbit (the sum Z + d cancels). First condition: the pixel
   goes to orbit A with d = z.
2. Orbit B ends before the pixel escapes. The pixel goes on with orbit A from index 0.
3. Orbit A ends before the pixel escapes (the seed is outside the Mandelbrot set). The pixel starts orbit A
   again from index 0.
4. A fold. The view contains a point whose orbit goes through 0. After that iteration the pixels around that
   point are very near 0: |z| is the distance from that point times a constant. The next iteration squares
   that small number: z^2 + c. The first condition is true for these pixels, and on orbit A the square is the
   delta itself: s' = U s s, with all the bits of a double-single number. Without orbit A the shader would have
   to form z^2 + c directly, and the square is below the last bit of c. The model without orbit A (and
   without the numbers below the `float` range) gives 66.5 % for measure 1a in the view `fold_1e-20` of the
   bar (64 x 64 pixels, radius 32, largest wrong group 1374 pixels). With orbit A it gives 100 %.

### When the path is used

The table of section 7 holds for the Julia view too. The conditions are those of the Mandelbrot plane
(family Polynomial, degree 2, escape algorithm, float textures, deep zoom not Off), and two more:

- Each part of the view centre is below 128. A reference point with a part of 256 or more ends its orbit at
  its first value, and the loop needs the second one.
- Each part of the seed is below 1e9, the limit that the centre of a Mandelbrot view has today.

In the other cases the page draws the Julia view with the double-single path, as before.
The smallest width of the Julia view is 1e-32 when the settings allow the path, and 1e-13 elsewhere.
As for the Mandelbrot plane, the smallest width does not look at the centre or at the seed. The page cannot
make a view outside the two conditions. The camera keeps each part of the centre in [-2, 2]. A seed is one of
these: the seed (0, 0) of the start of the page, a point of the Mandelbrot view, the first seed of a family,
the seed of a place of the gallery (the largest part is 1.7549), or a value of a link (-4 to 4). Settings that
only code can make (a centre part of 128 or more, a seed part of 1e9 or more) have the double-single path down
to 1e-32.

### Seed, links and bookmarks

- The seed stays a pair of 32 bit floats, as the settings of the app have it. The two orbits use its exact
  value. A seed with more digits (a deep Julia view for a point of a deep Mandelbrot view) is not part of
  this work.
- A link writes `jx` and `jy` of a deep Julia view of the GPU page with the rules of `mx` and `my` (section
  8), and the decoder reads them with all their digits by the same rule: only when the text has more than 17
  significant digits. `cr` and `ci` do not change. The smallest `jz` of the GPU page is 1e-32.
  As for `mx` and `my`, the page writes the digits when the camera of the view has an origin (a width below
  1e-9), for each family. A Julia view without the perturbation path draws its centre rounded to a `double`.
- A link of before has 17 significant digits at most in `jx` and `jy` and a `jz` of 1e-13 or more. With a
  `jz` of 4e-13 or more it decodes to the same values as before. One difference, found when the code was
  written: the decoder made a `jz` below 4e-13 (the limit of the CPU page) into 4e-13, also for the GPU page,
  whose Julia view went to 1e-13. A link of the GPU page with a `jz` from 1e-13 to 4e-13 now opens the view
  that it was made from. `mz` had the same rule until the deep zoom of the Mandelbrot set.
- Bookmarks store the link text, so they keep the digits.
- A new seed puts the Julia view back to its start view, as before.

### Limits

1. A fold needs twice the bits. After a fold, a view of the width w is a view of a width of about w^2 around
   c. The orbits have 192 fraction bits, and their rounding (2^-192 = 1.6e-58) is then as large as the
   distance between two pixels. Model, 64 x 64 pixels, c = i, the view centre on sqrt(-i) with 45 digits,
   measure 1a for the radius 32:

   | Width | 1e-20, 1e-22, 1e-24, 1e-25 | 1e-26 | 1e-27 | 1e-28 | 1e-30 |
   |---|---|---|---|---|---|
   | 1a % | 100.000 | 99.85 | 99.37 | 85.5 | 0 |

   The model with deltas of 104 bits gives 85.8 % at 1e-28, so the cause there is the orbit and not the
   delta. A 512 pixel image has smaller pixels, so there the limit is at a larger width (not measured). The
   app does not find this case: below a width of about 1e-25 the pixels around such a point have wrong
   counts. More fraction bits for the orbits would move the limit; that is not part of this work.
   From the formula, not measured: the picture has detail at that scale only when the set has detail next
   to c, at the scale w^2. The seed c = i is such a seed: 0 and c are points of its set. For the other two
   seeds of the bar, 0 is not a point of the set (it is in the interior, or it escapes).
2. Pixels that iterate for a long time after the view has opened. When the first pixels of a view escape, a
   delta is as large as z, and a double-single number holds the place of a point with 48 bits. Each
   iteration after that multiplies the distance between two near points. In the dust views of the bar the
   model gives another count for 0.2 % to 0.9 % of the pixels, and those are pixels that iterate for 200
   iterations or more after the first pixel of the image has escaped (the 8 dust images at 64 x 64 pixels:
   no pixel differs below 200, 0 % to 1.1 % differ from 200 to 400, 13 % to 28 % from 400 to 800, 70 % to
   100 % above 800). Point 2 of section 9 has 99.9 % and not 100 % on the GPU; that can be the same limit
   (not checked). See "Marked pixels".
3. The seed is a pair of floats (see above).
4. The centre of the view: see "When the path is used".

### Acceptance bar (fixed before the GPU results)

Views. Three seeds, one for each kind of orbit of the critical point. Each seed is the exact value of a pair
of 32 bit floats.

| Seed | c | Orbit of 0 | Set |
|---|---|---|---|
| rabbit | `-0.123000003397464752197265625 + 0.74500000476837158203125i` | goes to an attracting cycle of period 3 | has an interior |
| dendrite | `i` | 0, i, -1 + i, -i, -1 + i, ...: a repelling cycle | no interior; 0 is a point of the set |
| dust | `-0.800000011920928955078125 + 0.15600000321865081787109375i` | escapes: orbit A has 227 values | a dust of points, with spirals. The seed of the first view of the app |

The view centre of a seed is its fixed point alpha = (1 - sqrt(1 - 4c)) / 2, moved by (0.31, 0.17) widths of
the 1e-30 view. Alpha repels, so it is a point of the set, and the set turns around it. One more point, for
case 4 above: the point sqrt(-i) of the dendrite, moved by (0.31, 0.17) widths of the 1e-20 view. Its image
is 0, and it is in the view but not at its centre, so orbit B does not go through 0.
`Scripts/deepzoom/julia_points.py` calculates the points with decimal arithmetic only.

| Point | x | y | N | Multiplier at alpha |
|---|---|---|---|---|
| rabbit | `-0.276581952411925609150890492026361004989525305` | `0.479666056141617695810787904054194361718951343` | 1000 | 1.107 |
| dendrite | `-0.300242590220120419158909820749211388548532819` | `0.624810533843826586879604447443021444005234456` | 500 | 1.386 |
| dust | `-0.527503124528051084621402242574265630187838625` | `0.075912179483787049024250523609901044905564183` | 5000 | 1.066 |
| fold | `0.707106781186547524403944362104849039284835938` | `-0.707106781186547524399144362104849039284835938` | 500 | |

13 views, each with the escape radius 2 and the escape radius 32: 26 images of 512 x 512 pixels.

- rabbit, dendrite and dust at view widths of 1e-15, 1e-20 and 1e-30 (9 views);
- dust at 1e-32, the smallest width of the page;
- rabbit at 1e-30 as a tiled render: 1024 x 1024 pixels in 4 tiles, one pair of orbits for all tiles;
- fold at 1e-15 and 1e-20.

N. The rule of section 9 gives 1000 for the rabbit and 500 for the dendrite (the largest counts of the 1e-30
views are 763 and 268). For the dust it gives 2000 (99.5 % of the pixels escape before 1752). With N = 2000,
277 of 262 144 pixels of the 1e-30 view do not escape in the reference, and measure 1b would be taken on
them: a measure for an interior on a set that has none. So the dust has N = 5000, where all its pixels
escape (largest count 3063) and measure 1a has all of them.

Reference. `Scripts/deepzoom/reference.c` with `julia <seed x> <seed y>` in front of its arguments: z starts
at the pixel, c is the seed, and the first test comes after the first iteration (as in the shader). Its
Mandelbrot mode did not change: three views of section 9 at 64 x 64 pixels give the same bytes as the stored
references. The check with Python integers (1000 random pixels of each view, 320 bits) found no difference.

Measures. The four measures of section 9 with the same thresholds, and its rules ("If an image fails, the
code changes, not the thresholds and not the views"). One difference:

Marked pixels. The reference program is run 5 times for a view: at the centre of each pixel, and with all
pixels moved by 1e-12 of the view width to the left, to the right, down and up (5e-10 of a pixel of a 512
pixel image). A pixel whose count is not the same in the 5 runs gets a mark. Measure 1a is taken on the
escaped pixels without a mark. Measure 1a on all escaped pixels is reported too, without a threshold.
Measures 1b, 2 and 3 use all the pixels.

- Reason. The first model results for the dust were 99.0 % to 99.8 % for measure 1a at 64 x 64 pixels, and
  one variant of one image had 98.999 %: the measure was on the threshold for a cause that is not the method
  (limit 2). The move of 1e-12 is inside the error model of section 5 for these views (1.3e-13 to 1.2e-11
  view widths for 1100 to 3000 iterations), and it is the smallest of the four moves that were tried (1e-12,
  4e-12, 1e-11, 4e-11).
- What the marks are in the 26 images: 1.28 % to 1.31 % of the pixels of the dust views from 1e-15 to 1e-30,
  0.32 % at 1e-32, 1 pixel in three other images, and none in the rest.
- Evidence. In the 8 dust images at 64 x 64 pixels, each pixel that the model counted wrong has a mark. That
  holds for the three variants of the model that were run: the reference point at the view centre, 1.5 and
  1.2 view widths away from it, and -1.9 and 0.3 view widths away without the numbers below the `float`
  range (8 to 41 wrong pixels in an image, 14 to 60 marks).

Other conditions of this work (local issue 46):

- The 22 images of section 9 pass again.
- The frame time of the normal zoom, section 10: after <= before * 1.10 for each of its three views, and for
  one more view: a Julia view (the dust seed) at a width of 1e-6 (double-single).
- A link or a bookmark of before decodes to the same values (tests).

What this bar does not cover:

- The limits of the Mandelbrot bar hold here too: the editor on the development Mac, radii up to 32, images
  up to 1024 pixels, the screen path, and a reference point away from the view centre (Unity tests at 64 x 64
  pixels do the last two).
- Widths from 1e-9 to 1e-15. The model passes the three points at 9.9e-10, 1e-10 and 1e-12 (64 x 64 pixels).
  On the GPU there is one Unity test for this range, and it has no reference: it draws the dendrite point at
  a view size of 5e-10 with the perturbation path and with the double-single path (64 x 64 pixels), and 98 %
  or more of the pixels must have the same count.
- A fold below a width of 1e-20 (limit 1).
- Seeds other than these three, and view centres away from the set.
- Views that need more than about 3100 iterations.

### The model of the shader loop, and its results

`Scripts/deepzoom/shader_model.c` is the loop of the shader in C: `float` numbers, the double-single sums and
products of the shader in the same order (compiled without fused operations), the orbits with 192 fraction
bits from GMP integers and stored as the app stores them, the pixel offset from the pixel index, the rebase
rule. It writes the format of the GPU images, so `bar.py compare` measures it. It is not the shader: it shows
that the method and its numbers are right before the shader exists. The acceptance is the bar on the GPU.

- The model against the GPU. In its Mandelbrot mode the model passes the 22 images of section 9 at 64 x 64
  pixels. Point 2 has 99.93 % to 99.95 %; the GPU has 99.91 % to 99.94 % at 512 x 512 pixels (section 12).
- The method. A build of the model with pairs of `double` (about 104 bits) gives 100 % of equal counts on
  all pixels of the 26 images at 64 x 64 pixels, but for 1 pixel in each of the two images of `dust_1e-30`
  (a marked pixel). So the
  differences of the `float` model come from the 48 bits and not from the two orbits or the rebase rule.
- The `float` model, 512 x 512 pixels (the tiled view 1024 x 1024), U = 2^-83:

  | Views | 1a % (no mark) | 1a % (all) | 1b % | 2 (pixels) | 3 % |
  |---|---|---|---|---|---|
  | rabbit 1e-15, 1e-20, 1e-30 and tiled | 100.000 | 100.000 | 100.000 | 0 | 0 |
  | dendrite 1e-15, 1e-20, 1e-30 | 100.000 | 100.000 | (no such pixels) | 0 | 0 |
  | dust 1e-15, 1e-20, 1e-30 | 100.000 | 99.326 to 99.340 | (no such pixels) | 3 or 4 | 0 |
  | dust 1e-32 | 100.000 | 99.828 to 99.829 | (no such pixels) | 2 | 0 |
  | fold 1e-15, 1e-20 | 100.000 | 100.000 | (no such pixels) | 0 | 0 |

  The 26 images pass. They pass at 64 x 64 pixels too, also without the numbers below the `float` range and
  with the reference point away from the view centre.
- Not in the model: the compiler of the GPU, the texture sampler, the tiles (the model draws the tiled view
  as one image) and the screen path.

### Pull request

One pull request, in this order: this section with the scripts; the two orbits and the shader block; the
page (smallest width, links); the tests with their stored references; the results in this document.

### Results

Measured in the Unity editor 6000.7.0f1 in batch mode on the development Mac (Apple M1 Max, Metal). The shader
files of the measurement are those of the pull request (blobs: `Escape2D.shader` 6f6fba0, `YAFE2DCommon.cginc`
7d73771, `YAFEDoubleSingle.cginc` 88f29ba, the last one as on master).

The bar. `Scripts/deepzoom/bar.py compare <references> <images> julia` on the images that
`DeepZoomBarImages.WriteTheImagesOfTheJuliaBar` writes (512 x 512 pixels; the tiled view 1024 x 1024 in 4
tiles). All 26 images pass.

| Views | 1a % (no mark) | 1a % (all) | 1b % | 2 (pixels) | 3 % |
|---|---|---|---|---|---|
| rabbit 1e-15, 1e-20, 1e-30 and tiled | 100.000 | 100.000 | 100.000 | 0 | 0 |
| dendrite 1e-15, 1e-20, 1e-30 | 100.000 | 100.000 | (no such pixels) | 0 | 0 |
| dust 1e-15, 1e-20, 1e-30 | 100.000 | 99.280 to 99.340 | (no such pixels) | 3 or 4 | 0 |
| dust 1e-32 | 100.000 | 99.819 and 99.823 | (no such pixels) | 2 | 0 |
| fold 1e-15, 1e-20 | 100.000 | 100.000 | (no such pixels) | 0 | 0 |

- No pixel without a mark has another count than the reference, in each of the 26 images (counted). So
  "100.000" in the column without marks is not a rounded number.
- All the pixels with another count are marked pixels of the dust views: 1731 to 1888 of the 3344 to 3427
  marked pixels of an image from 1e-15 to 1e-30, and 464 and 475 of the 828 and 836 at 1e-32. About half of
  the marked pixels have the count of the reference.
- The interior of the rabbit (181 714 to 182 921 pixels of an image; 731 718 in the tiled view) has no pixel
  that escapes on the GPU.
- The model and the GPU. The model gave 99.326 % to 99.340 % and 99.828 % to 99.829 % for the dust in the
  column with all pixels, and the same largest groups (3 or 4 pixels, and 2).
- One pair of orbits for each image, also for the 4 tiles: 1690 values for the rabbit (1001 and 689), 724 for
  the dendrite, 1335 for the dust, 618 for the fold. Their calculation and upload: 0.4 ms to 1.2 ms (one
  time 2.0 ms).
- The widths that local issue 46 names (1e-20 and 1e-30) and the three kinds of seed are in this table. The
  bar compares each pixel with the count of the reference program.

The 22 images of section 9 again, with the shader of this work: all pass, and each number of the table of
section 12 is the same as before (measure 1a 99.913 % to 99.939 % for point 2 and 100.000 % for the others,
largest group 2 pixels or less). The view of section 13 (`valley_1e-30`): 99.444 % and 99.434 %, largest group
3 pixels, as before.

Frame time of the normal zoom (section 10). 1024 x 1024, median of 30 draws, 7 rounds with the shader of
master 8b801ff ("before", a copy with its include files) and the shader of this work ("after") in turn. The
number of a view is the median of its 7 medians.

| View | Before (ms) | After (ms) | After / before | Bar |
|---|---|---|---|---|
| whole set (`float`, 500 iterations) | 1.155 | 1.168 | 1.011 | <= 1.10 |
| Seahorse Valley 1e-2 (`float`) | 1.891 | 1.951 | 1.032 | <= 1.10 |
| Seahorse Valley 1e-6 (double-single) | 23.135 | 22.139 | 0.957 | <= 1.10 |
| Julia set, dust seed, 1e-6 (double-single) | 15.597 | 15.314 | 0.982 | <= 1.10 |

- Other programs used the Mac during this measurement: the 7 medians of the whole set go from 1.08 ms to
  1.85 ms (after) and from 1.09 ms to 1.44 ms (before). The smallest time of one draw in the 7 rounds, after
  and before: 0.895 and 0.893 ms, 1.612 and 1.616 ms, 20.2 and 20.3 ms, 13.5 and 13.6 ms.
- The `float` and double-single variants have the same loop source as before. The new block is in the
  variant with `_PERTURB` and `_JULIA` only. The include file of all variants declares one more uniform
  (`_RefStart`), and only the new block reads it.

Frame time of the deep Julia views (no bar). 1024 x 1024, median of 30 draws, two rounds.

| View | N | Frame (ms) |
|---|---|---|
| rabbit 1e-30 | 1000 | 47 to 50 |
| dendrite 1e-30 | 500 | 11 to 12 |
| dust 1e-15 | 5000 | 45 to 47 |
| dust 1e-30 | 5000 | 72 to 73 |

- The deep views of the Mandelbrot set in the same run: 2.6 to 3.2 ms (point 1, 1e-10), 25 to 27 ms (point 1,
  1e-30, N = 1000), 177 ms (point 2, 1e-30, N = 5000). Section 12 has 2.5 to 2.8, 24 to 25 and 182 to 190.
- Reference orbit, calculation and upload: 0.49 ms for 1000 iterations, 4.7 ms for 10 000 (median of 7). A
  Julia view has two orbits; the orbit of 0 is calculated again only for a new seed or a new N.

The page. A PlayMode test opens the link of a dust view of 1e-20 (`jx` and `jy` with 45 digits). The view
centre has the 45 digits, and the perturbation path draws the Julia view. The link of the page has the
centre with an error of 1e-27 or less (the digits that a view of this size needs), and that link opens the
same view and gives the same text again. The smallest width is 1e-32, a new seed gives the start view, and
the Burning Ship stops at 1e-13. The picture that the test saves was read: the spiral of the dust, without
blocks.

Colours. The bar and the stored references use the probe output (the count of each pixel). One Unity test
draws the colours of the page: the dendrite point at a view size of 5e-10 with Smooth Rainbow and with the
two orbit traps, with the perturbation path and with the double-single path (64 x 64 pixels). The test needs
95 % of the pixels with the same colour in the two pictures (a difference of 8 of 255 or less in each
channel). Measured: 4092, 4094 and 4081 of the 4096 pixels (99.6 % or more).

An orbit with two values (a view centre or a seed far from the set: the second value is above 256). A Unity
test draws two such views: each pixel escapes with the count 0. One more test, added after the review: the
seed 300 with a view centre near i sqrt(300), where the first value of each pixel is near 0 and a pixel can go
to the orbit of 0, which has two values. Each pixel escapes with the count 1.

Tests. The two full suites at commit ae56b5d: EditMode 987 of 993 passed, and the other 6 are the tests that
write images or measure (they run only when they are selected by name). PlayMode 177 of 178 passed, and the
other one writes videos. After that commit came the two tests above, from the review, and this text. EditMode
again with them: 992 of 998 passed, and the other 6 are the same 6.

The stored references of the Unity tests (the 13 views at 64 x 64 pixels; the tiled view at 128 x 128): 300
random pixels of each file were calculated again with Python integers of 320 bits. No difference in the 3900
pixels.

WebGL, measured after the merge. Two local WebGL builds, no deploy: master 761e819, and the commit that
fixes local issue 55 (see below). Browsers without a window on the Apple M1 Max: Chromium 161 (ANGLE on
Metal) and the WebKit build 27.2 of Playwright ("Apple GPU"). The page is 1280 x 800 CSS pixels and the Julia
view is its right half.

- Views: dust at 1e-15, 1e-30 and 1e-32 (N = 5000), rabbit at 1e-30 (N = 1000), dendrite at 1e-20
  (N = 500). No console error. The address keeps `jz` and the digits of `jx` (25 to 42 characters), also
  after a drag.
- Each screenshot against the 512 x 512 reference counts of the view. A sample is a reference pixel whose 5 x
  5 neighbours have its count; the colour of the page there must be the colour of that count (the legacy
  colormap, 4 of 255). The bar is 99 % of the samples, fixed before the first result. The colour that the
  check accepts for a count changed after the first result with 761e819: see local issue 55 below. Measured:
  100.000 % for each view, with 45 118 to 133 692 samples for a view and 9 to 45 different counts. The borders
  between two counts are not samples: the Unity tests compare all the pixels.
- Chromium with 761e819: the five views. Chromium and WebKit with the fix: dust at 1e-15 and 1e-30, rabbit at
  1e-30 and dendrite at 1e-20. The seahorse view of the Mandelbrot plane at 1e-20 has the same result
  (9932 samples) in the two browsers.
- Time in Chromium with 761e819 (the Mac had other work): the picture is complete 2.8 s to 3.8 s after the
  loading bar goes away, and 0 s to 0.8 s after a drag of 1.0 s to 1.5 s. The median frame is 16.7 ms at rest
  and in the drag.

Local issue 55, found in this check. With 761e819 the legacy colormaps of the GPU page lost most of their
colours: "Colormap 1 (Sin)", which these views use, had two levels for each channel in the two browsers (8
colours and black). With the full formula as the only right colour, the check above gives 0 % to 1 % of the
samples for four of the five views of 761e819, and 82 % for the rabbit view (a pixel that does not escape is
black with the two colours). After that first result the check got the two-level colour of a count as a second
right colour, to compare the counts: 100.000 %. The counts were right. The cause is not in the deep path: the
GLSL that Unity generates for WebGL kept the truth value `escaped` in a float variable as the bits 0xFFFFFFFF,
a NaN, and made a bit AND of the legacy colour with it. Measured in a WebGL 2 program of the same shape:
Chromium on Metal and WebKit keep the bits 0x7FC00000 of that NaN, and SwiftShader keeps all of them.
`yafe_shade` now multiplies the colour by `escaped ? 1.0 : 0.0`, which is an AND with the bits of 1.0 and
gives 1.0 for each NaN. The colour goes to the range 0 to 1 before the multiplication, because an infinite
value of tan() times 0 is a NaN. That step does not change the pictures of the three legacy colormaps in the
two browsers: 0 of the 354 000 pixels of each view differ between a build without it and a build with it. The
app for iOS in a simulator (iPhone 17 Pro, iOS 27.3) draws the same pictures with a build of 761e819 and with a
build that has the step: for "Colormap 1 (Sin)" and for "Colormap 3 (Tan)", 0 of the 3 162 132 pixels of the
screen differ. With the fix the check accepts only the full formula of the colour, and the numbers are those
above. The other bit
operations of the generated code are right for each NaN (an AND with the bits of 1.0, a comparison with zero)
or do not use a truth value (the XOR with `_DSOne`). `WebGlShaderCodeTests` compiles each shader of the app
for WebGL with each combination of its local keywords (99 variants). It fails for a bit AND or OR of the bits
of two float variables, for a bit NOT of one, and for an AND with a constant whose bits are not all in
0x7FC00000 (0.6 would give 0.5): 68 lines before the fix, none with it. The check reads one line at a time, so
it does not see a truth value that the code copies to an integer variable first. It reads a constant as a whole
number (the digits at the end of a name such as `u_xlati39` are not a constant) and each part of a vector of
constants (`uvec3(1065353216u, 1058642330u, 0u)`). From a vector with a part that is not a number it reads only
the number next to the AND. A negative decimal number counts as wrong, because it has the sign bit.

The app for iOS, measured after the merge of the fix. A simulator build of 34a6f54 in an iPhone 17 Pro simulator
with iOS 27.3 (1206 x 2622 pixels, Julia as the main view): dust at 1e-15 and at 1e-30 against the same
reference counts, with the samples above the small view: 100.000 % (19 790 and 22 605 samples). The small
Mandelbrot view was empty in these captures: local issue 58, in `docs/design/README.md`.

Not checked:

- A browser with a window, Safari, Firefox, and a browser on a phone.
- A real iPhone or iPad (the simulator check is above), and a GPU that is not Apple silicon.
- The things in "What this bar does not cover".

## 16. Skip iterations (local issue 48)

This section was written before the code. Its first commit has the comparison, the method, the rules and the
bars. No model result, no GPU result and no time of this work existed then.

### Why

The shader calculates each iteration of each pixel. In `valley_1e-30` the pixels escape after 8248 to 9974
iterations (section 13). For most of these iterations the deltas of all pixels are far smaller than the
reference orbit, and the pixels move together. One formula can give the state of each pixel after that part.

### Two known methods

- Series approximation. After n iterations the delta of a pixel is a polynomial in its offset dc. The CPU
  calculates the first K coefficients one time for the image. Each pixel puts its dc into the polynomial and
  starts the loop at iteration n. ([K. I. Martin, "SuperFractalThing Maths"][sft], equations 2 to 5; [C.
  Heiland-Allen, 2021][mathr21], "Series Approximation".)
- Bilinear approximation (BLA). The term d^2 of one iteration is left out when |d| is small: d' = 2 Z d + dc.
  A run of l such iterations is one linear step d' = A d + B dc. A table has the steps for runs of 1, 2, 4, ...
  iterations, each with the largest |d| for which it is permitted. The loop takes the longest permitted step
  at each index. ([C. Heiland-Allen, 2022][mathr22], "Bilinear Approximation"; [P. Thompson, 2023][phil23].)

[sft]: https://web.archive.org/web/20140628114658/http://www.superfractalthing.co.nf/sft_maths.pdf
[mathr21]: https://mathr.co.uk/blog/2021-05-14_deep_zoom_theory_and_practice.html
[mathr22]: https://mathr.co.uk/blog/2022-02-21_deep_zoom_theory_and_practice_again.html
[phil23]: https://philthompson.me/2023/Faster-Mandelbrot-Set-Rendering-with-BLA-Bivariate-Linear-Approximation.html
[phil22]: https://philthompson.me/2022/Series-Approximation-and-the-Mandelbrot-set.html
[pers]: http://persianney.com/fractal/fractalNotes.pdf
[mt7]: https://github.com/mtraverso3/mandelbrot/pull/7
[glget]: https://registry.khronos.org/OpenGL-Refpages/es3.0/html/glGet.xhtml

| | Series approximation | BLA |
|---|---|---|
| Precision | The bar needs deltas with about 40 bits (section 12, "History of the bar"). A polynomial of degree K leaves out terms of the size (\|d\| / r)^K: more terms keep the precision while d grows. | A step leaves out d^2, so its error is \|d\| / \|2 Z\|. For an error of 2^-48 the step is permitted only while \|d\| < 7e-15 for \|Z\| = 1. In a view of 1e-15 the pixels are there after a few iterations. The author of [one implementation][mt7] reports the same for a view in Seahorse Valley: 2^-24 is 9 times faster with 27.7 % of the pixels changed, 2^-32 is 30 % faster with 12 %, and 2^-36 gives no gain. |
| Rebasing | One skip, from iteration 0. It must stop before the first iteration at which a pixel of the image can rebase. After the skip the loop has the state of today, and rebasing is as before. | Skips at each place of the orbit, also after a rebase. This is its large advantage: near a small copy of the set a pixel rebases one time in each period, and BLA skips a part of each period. |
| Orbit texture | No change. The K coefficients are K uniform vectors. | A table with about 2 entries for each value of the orbit ([source][mathr22]: "a BLA table with 2M entries"). With 48 bits an entry has 9 floats (A, B, radius), so 3 texels: 6 more texels for each orbit value, 7 times the texture of today. |
| WebGL and iPhone | An OpenGL ES 3.0 device has 224 uniform vectors or more for a fragment shader ([glGet][glget]). K = 16 needs 16 of them. No more texture reads. All pixels skip the same number of iterations, so the pixels that a GPU draws together stay together. | 60 000 more texels for N = 10 000. A texture read of the radius in each pass of the loop, and more reads for each level that is tried. Pixels that are drawn together take different steps. |
| Shader change | One block before the loop. The loop stays character for character. A skip of 0 gives the loop of today. | A second kind of step in the loop, and the search for the longest step. |
| Known problem | The usual stop rule looks at some probe points or compares two terms ([source][phil22]). [Persianney][pers] (3.2.3) names the right measure, the error divided by the derivative, and says that the derivative "has no lower bound, so it's unclear how to proceed". The rule below gives a lower bound. | The radius rule is "a bit handwavy" in the words of [its description][mathr22]. |

**Choice: series approximation.** The page stops at a width of 1e-32 and the bar asks for 40 bits. That is the
range in which BLA has little room: from a width of 1e-30 to |d| = 7e-15 is about half of the way to the
escape, and from 1e-15 it is nothing. The series does not have that limit, needs no texture, and leaves the
loop as it is.

What this choice does not give: a view of a small copy of the set (`minibrot_1e-30`). There the pixels rebase
at the first period of the copy (42), so the series skips 41 iterations or fewer. BLA would help there. The
two methods can work together (first the series, then BLA in the loop), so this choice does not block that
later work. The model below counts the iterations for both methods, to test the choice with numbers.

### Method

R is the radius of a disc around the reference point C that contains the centres of all pixels of the image.
With x = dc / R (|x| <= 1) the delta after n iterations is

    d(n) = a(n,1) x + a(n,2) x^2 + ... + a(n,K) x^K + e(n),        |e(n)| <= E(n).

The coefficients come from the loop of section 3, order by order:

    a(n+1,1) = 2 Z(n) a(n,1) + R
    a(n+1,k) = 2 Z(n) a(n,k) + sum of a(n,i) a(n,j) for i + j = k          (k = 2 .. K)

With D(n) = |a(n,1)| + ... + |a(n,K)|, which is a limit for the polynomial, the part that is left out has the
limit

    E(n+1) = (2 |Z(n)| + 2 D(n) + E(n)) E(n) + sum of |a(n,i)| |a(n,j)| for i + j > K,      E(0) = 0.

This is a limit for all points of the disc, not a test at some probe points. It does not contain the rounding
errors of the coefficients. They are `double` numbers (53 bits), and the loop that they replace has about 48
bits. The model compares the result with the exact orbit. A coefficient of a high order can be below the
`double` range at the first iterations and becomes 0. Such a term is smaller than 1e-270 of the delta later.

### The validity test: when a skip to iteration n is permitted

All four conditions must hold.

1. Error. Section 5 measures an error of a delta as a move of the pixel. The derivative of the polynomial is
   nowhere smaller than M(n) = |a(n,1)| - 2 |a(n,2)| - 3 |a(n,3)| - ... - K |a(n,K)|. So the error e(n) is a
   move of the pixel by E(n) / M(n) radii or less. Condition: M(n) > 0 and E(n) <= 2^-48 M(n). That is the size of
   one rounding error of the loop.
2. No rebase in the skipped part: |Z(m)| >= (1 + sqrt(2)) (D(m) + E(m)) for m = 1 .. n. Then |z| >= sqrt(2) |d|
   for each pixel, so the largest component of z is not smaller than that of d, and the rule of section 6 does
   not rebase. This is the condition "not near a rebase". The series never skips over an iteration at which a
   pixel of the image could rebase.
3. No escape in the skipped part: |Z(m)| + D(m) + E(m) < escape radius for m = 1 .. n. So the count of each
   pixel at the start of the loop is n.
4. n <= N - 1 and n <= (index of the last orbit value) - 1. The loop runs one time or more, and the second
   rebase rule (the end of the orbit) stays in the loop.

The skip goes to the largest n for which all the conditions hold, with conditions 2 and 3 for each m up to n. The
calculation stops at the first n that breaks a condition. When no n is permitted, the skip is 0.

No skip with orbit traps (`_ORBIT_TRAP`): the trap needs the distance at each iteration, also at the skipped
ones. No skip in the Julia plane in this work. The same series works there (a start value x R and no added R),
but it needs the 26 images of section 15 again.

### What is stored

- C#: `OrbitSeries` calculates the coefficients from the orbit values as `double` numbers. `DeepOrbit` has them
  before it writes a value as two floats, and keeps them in a second array. (The first version of this text
  took the pairs of floats. The model showed that they are the largest error: see the results.) It
  belongs to the `ReferenceOrbit` and is calculated again when the orbit changes, when the disc does not
  contain the image any more ("The rules of the code" has the rule for a drag), or when the radius of the image
  is less than half of R (a smaller disc gives a longer skip).
- Uniforms: `_SeriesTerms`, K vectors with the coefficients as pairs of floats (high and low parts of Re and Im), in
  the unit U and scaled to a power of two P > R, so dc / P is exact; and `_SeriesInfo` with n (0 = no skip), U / P
  and (R / P)^2.
- The orbit texture does not change.
- Shader, before the loop of the Mandelbrot plane: s = the polynomial (Horner, double-single), m = n, Z = Z(n), and the
  loop starts with the count n and runs N - n times. A pixel outside the disc starts at iteration 0.

K is 16, or 8, 24 or 32 if the model shows that the mean of (iterations that are left + K) is more than 10 %
smaller with it over the views of the bar and `valley_1e-30`.

### The rules of the code

These rules came with the code, after the results of the model. `OrbitSeriesTests` and `OrbitSeriesGpuTests` are
their tests.

- One owner. `ReferenceOrbit` has the orbit, the series and the number of the orbit that the series belongs to. A
  series of another orbit is never used: the number is compared before each use.
- Pan and pinch. R is 1.02 times the smallest radius that contains the image, because the screen path rounds a view
  out to whole pixels. The series is calculated again when the image with this margin is not in its disc, or when
  R is more than 2 times too large. In a drag away from the reference point and in a pinch out each frame needs a
  larger disc than the frame before. So a disc that became too small by a factor of 1.25 or less gets 1.25 times
  the radius that it needs: a drag over 1.2 view widths calculates 4 series after the first one, and not one for
  each frame. The skip is then a little shorter, until the next series. A larger step gets the exact disc: it is
  for example the step from the view to a picture that is wider. The shader also looks at each pixel: outside
  the disc it does not skip.
- Tiles. The orbit and the series are those of the whole image. A tile has only its own offset, so all tiles of a
  picture or of a video frame skip the same iterations. Before this work each tile asked for an orbit near its own
  centre. In an image much wider than the view the last tiles could then get another orbit.
- The escape radius and N come from the material, not from the settings: a zoom video keeps the escape radius of its
  first frame. A change of one of them gives a new series with the same orbit.
- Each `Apply` of a view on the perturbation path writes `_SeriesInfo`, also when it is 0 (orbit trap, Julia set,
  switch off). So the perturbation path never reads the value of a view before. The other paths do not read it.
  The block is not in the variants with `_ORBIT_TRAP`, and not in the Julia loop.
- `FractalShaderSetup.SkipIterations = false` gives the loop from iteration 0. It is for comparisons and has no
  control in the app.
- A coefficient that is smaller than 2^-80 of the first one becomes 0, and its size goes to E(n). Most iterations then
  need less than 16 terms. The model in C does not do this. The tests compare the two skips.

Two numbers still count all the iterations: `ExportGeometry.GpuTileSize` and `ViewCacheBudget.Units`.

- The tiles of an export are smaller than they could be. That is safe.
- The budget of the screen learns from the frame times (section 14), so with the skip it grows until its draws take the
  time of before. When the same view then gets an orbit trap, which has no skip, the first draw can take up to
  about 10 times as long (the blocks of `valley_1e-30`: 8847 and 898), and then the budget cuts itself. That frame
  was not measured. A budget that counts N - n would not remove this: in that view it would expect a factor of 4.9.

### Bars (fixed before the results)

1. Time, `valley_1e-30`, 512 x 512 pixels, N = 10 000, one Unity session, the shader of before and the shader of
   this work in turn, 7 rounds, a draw with a synchronous read: **median after <= median before / 4**.
   Reason: the delta grows from 1e-30 to 1 in about 8300 iterations, so by the same factor in each iteration
   on average. If the series holds until |d| is 1e-3 to 1e-4, it skips 87 % to 90 %. Some pixels need up to 9974
   iterations, and the pixels that a GPU draws together wait for the slowest one. That takes a part of the gain,
   so the bar is 4 and not 7.
2. Time with a new orbit, the same view: orbit, series, uploads and one draw together <= before / 3.
3. A view without a gain does not get slower: `minibrot_1e-30`, 512 x 512, N = 2000: after <= before x 1.10.
4. Section 9: the 22 images pass with the same thresholds, and `valley_1e-30` passes the four measures.
5. Section 10: the normal zoom, after <= before x 1.10.
6. The model on the CPU, before the shader (part 1 of the work). Against the reference program at the widths
   1e-15, 1e-20 and 1e-30, for the views of section 9 and `valley_1e-30`: each image that passes measures 1a, 1b
   and 2 without the skip passes them with it, and the number of pixels with a wrong count is not larger than
   without the skip by more than 0.1 % of the pixels. If the skip is below 50 % of the iterations of
   `valley_1e-30`, the work stops and the report says so.

### Results of the model (bar 6: pass)

`Scripts/deepzoom/shader_model.c` has the skip now (`series=16`), and `bar.py skip` compares its counts with the
reference program, for the 11 views of the bar and `valley_1e-30`, each with the radii 2 and 32, without the skip
and with it. These are results of the model on the CPU. The shader did not exist.

128 x 128 pixels (the tiled view 256 x 256), radius 32. "Wrong" is the number of pixels with a wrong count.

| View | Skip | Passes, before | Passes, after | Blocks, before | Blocks, after | 1a % and wrong, before | 1a % and wrong, after | Changed counts |
|---|---|---|---|---|---|---|---|---|
| minibrot 1e-15 | 40 | 48 | 8 | 51 | 11 | 100.000, 0 | 100.000, 0 | 0 |
| minibrot 1e-20 | 41 | 75 | 34 | 78 | 37 | 100.000, 0 | 100.000, 0 | 0 |
| minibrot 1e-30 | 41 | 403 | 362 | 512 | 471 | 100.000, 0 | 100.000, 0 | 0 |
| seahorse 1e-15 | 1243 | 1413 | 170 | 1560 | 317 | 99.963, 6 | 99.969, 5 | 8 |
| seahorse 1e-20 | 1787 | 1958 | 171 | 2111 | 324 | 99.951, 8 | 99.957, 7 | 10 |
| seahorse 1e-30 | 2875 | 3045 | 170 | 3196 | 320 | 99.963, 6 | 99.969, 5 | 7 |
| spiral 1e-15 | 116 | 131 | 15 | 141 | 25 | 100.000, 0 | 100.000, 0 | 0 |
| spiral 1e-20 | 156 | 172 | 16 | 181 | 25 | 100.000, 0 | 100.000, 0 | 0 |
| spiral 1e-30 | 237 | 252 | 15 | 263 | 26 | 100.000, 0 | 100.000, 0 | 0 |
| seahorse 1e-32 | 3093 | 3263 | 170 | 3414 | 321 | 99.939, 10 | 99.957, 7 | 10 |
| minibrot 1e-30, tiled | 41 | 403 | 362 | 462 | 421 | 100.000, 0 | 100.000, 0 | 0 |
| valley 1e-30 | 7950 | 8419 | 469 | 8847 | 898 | 99.524, 78 | 99.707, 48 | 77 |

The radius 2 gives the same skips, and 50 wrong pixels of 16 384 in the valley view (79 without the skip).
Measure 1b is 100 % and the largest group of wrong pixels is 2 or less in all 24 images. At 64 x 64 pixels, where the
fresh references of the 11 views without tiles are the same bytes as the stored fixtures, the 24 images pass too.

- All 24 images pass. No pixel of the minibrot and spiral views has a wrong count, with or without the skip.
- "Passes" is the number of times that a pixel runs the loop. "Blocks" is the mean over blocks of 8 x 8 pixels of the
  largest number in the block. It stands for the pixels that a GPU draws together; the true size of such a
  group on a GPU was not looked up or measured. For `valley_1e-30` the passes go down by a factor of 18 and the
  blocks by a factor of 9.9. The 16 terms cost about as much as 16 passes. So the bar of a factor of 4 for
  the time stays as it is, and it is not proved by these numbers.
- The error at the end of the skip, for 25 pixels of a 64 x 64 image against their exact orbits (192 bits), as
  a move of the pixel in view widths:

  | View | Skip | Series, rms | Series, largest | Loop of today, rms | Loop of today, largest |
  |---|---|---|---|---|---|
  | seahorse 1e-15 | 1243 | 5.9e-14 | 8.4e-14 | 1.9e-13 | 2.9e-13 |
  | seahorse 1e-20 | 1787 | 8.5e-14 | 1.2e-13 | 2.8e-13 | 4.3e-13 |
  | seahorse 1e-30 | 2875 | 1.4e-13 | 1.9e-13 | 4.6e-13 | 7.5e-13 |
  | valley 1e-30 | 7950 | 4.0e-13 | 5.7e-13 | 2.3e-12 | 3.4e-12 |

  The state after the skip is nearer to the exact orbit than the state of the loop, in each of the 11 views
  (minibrot and spiral: 1.8e-15 to 1.3e-14 and 5.3e-15 to 2.9e-14, rms). With the orbit values as pairs of floats
  the series had the same error as the loop (2.2e-12 for the valley view at 64 x 64 pixels, 36 pixels), so that
  error comes from the 48 bits of the stored orbit.
- K. The mean of (passes + K) over the 11 different views (32 x 32 pixels, radius 32) is 219.4 for K = 8, 161.0
  for 16, 147.8 for 24 and 145.6 for 32. 32 is 9.6 % better than 16, which is not more than 10 %. So K = 16.
- What ends the skip: the error (condition 1) in the seahorse and valley views and in the 1e-30 view of the spiral,
  a possible rebase (condition 2) in the others.
- A reference point 1.5 and 1.2 view widths away from the centre: the skip is 0 to 181 iterations shorter (valley:
  7769), and the number of wrong pixels is 0 to 4 of 4096, and 26 for the valley view (without the skip and with
  the reference point at the centre: 0 to 3, and 26). Numbers below the `float` range as 0: no change.
- Time of the series for `valley_1e-30` in C: about 2 ms (the program takes 20.4 ms without it and 22.3 ms with it,
  median of 9, on a Mac with other work). The results on the GPU have the time of the C# code.

The other method, with numbers. The same model with a table of linear steps (`bla=48`, `32`, `24`), 64 x 64 pixels,
radius 32. "Wrong" is the number of pixels with a wrong count, of 4096.

| View | Loop: passes, wrong | Series, K = 16 | BLA 2^-48 | BLA 2^-32 | BLA 2^-24 |
|---|---|---|---|---|---|
| minibrot 1e-15 | 48, 0 | 8, 0 | 46, 0 | 33, 0 | 27, 0 |
| minibrot 1e-30 | 402, 0 | 361, 0 | 107, 0 | 81, 0 | 72, 0 |
| seahorse 1e-15 | 1413, 2 | 170, 2 | 1404, 2 | 1042, 22 | 780, 96 |
| seahorse 1e-30 | 3044, 2 | 169, 2 | 1567, 2 | 1044, 19 | 780, 70 |
| spiral 1e-30 | 252, 0 | 15, 0 | 128, 0 | 89, 1 | 71, 2 |
| valley 1e-30 | 8421, 26 | 471, 22 | 4385, 25 | 2891, 73 | 2144, 300 |

- With the precision that the bar needs (2^-48) BLA skips half of the iterations at 1e-30 and almost nothing at
  1e-15, as the comparison said. 2^-32 and 2^-24 fail measure 1a in `valley_1e-30` (98.2 % and 92.7 %), and 2^-24
  also in the seahorse views (97.7 % to 98.3 %).
- In `minibrot_1e-30` BLA is much better: 107 passes and not 361. The series gives only 10 % there. That is the
  known gap of this choice.

Julia sets, for later work: the model with the series on the 12 views of section 15 without the tiled one (64 x
64 pixels, radius 32) skips 317 to 656 iterations of the rabbit (805 to 906 passes without it), 102 to 207 of the
dendrite (114 to 219), 503 to 1099 of the dust (605 to 1143), and 0 of the fold. No pixel without a mark has a wrong
count.

Not covered by the model: the compiler of the GPU, the texture sampler, the screen path, tiles with their own
offset, and the time.

### Results on the GPU (bars 1 to 5: pass)

Unity 6000.7.0f1 in batch mode with Metal, on the development Mac, 25 December 2026. Load average 12 before the
times and 10 after them. "Before" is the shader of master (28f588a) under another name, in the same run.

Bars 1, 3 and 5: the median of 7 rounds, each with the median of 30 draws, in turn.

| View | Pixels | Before, ms | Skip off, ms | After, ms | After / before | Bar |
|---|---|---|---|---|---|---|
| valley 1e-30, N = 10 000 | 512 x 512 | 118.49 | 117.90 | 12.04 | 1 / 9.8 | 1 / 4: pass |
| seahorse 1e-30 | 512 x 512 | 44.01 | 43.68 | 5.11 | 1 / 8.6 | |
| seahorse 1e-15 | 512 x 512 | 21.87 | 21.70 | 5.15 | 1 / 4.2 | |
| minibrot 1e-30, N = 2000 | 512 x 512 | 10.57 | 10.50 | 10.14 | 0.96 | 1.10: pass |
| whole set (float) | 1024 x 1024 | 1.15 | | 1.16 | 1.01 | 1.10: pass |
| seahorse 1e-2 (float) | 1024 x 1024 | 1.85 | | 1.89 | 1.02 | 1.10: pass |
| seahorse 1e-6 (double-single) | 1024 x 1024 | 21.27 | | 21.38 | 1.01 | 1.10: pass |
| Julia dust 1e-6 (double-single) | 1024 x 1024 | 14.39 | | 14.23 | 0.99 | 1.10: pass |

Bar 2, a new view of `valley_1e-30` (orbit, series, uploads and one draw together): 19.7 ms with the skip and 122.6 ms
with the switch off, median of 9 each, in turn. That is 1 / 6.2 (bar: 1 / 3, pass). The orbit takes 5.2 ms of it and
the series 2.1 ms. The series alone, 60 times in one object: median 2.10 ms, smallest 2.03, largest 2.16. These are
times of the C# code in the editor (Mono). The time in a browser was not measured.

Bar 4, the images of `DeepZoomBarImages` against the 512 x 512 references:

- The 22 images of section 9 pass, and the 2 of `valley_1e-30`. Measure 1a is 99.963 % or more in the seahorse views,
  100 % in the minibrot and spiral views, and 99.705 % in the valley view (99.434 % without the skip). Measure 1b
  is 100 %, the largest group is 2 pixels, and measure 3 is 0.
- With the switch off, these 24 images have the same bytes as the images of 23 December (commit bed77c4). The 26
  Julia images have the same bytes too, and pass. In the run of the times, the shader of 28f588a and the new shader
  with the switch off give the same counts and the same z, for 64 x 64 pixels of the 4 deep views of the table.
- The skips are those of the model, or 1 to 3 shorter (`valley_1e-30`: 7947 and 7950). The disc has the margin of 1.02.

Not measured: an iPhone, a browser with WebGL (the tests translate the shader for it, but do not draw), and the frame
time on the screen while the finger moves.
