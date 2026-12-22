# Deep zoom with perturbation theory

Design of local issue #6. It was written before the code. The acceptance bar in section 9 was fixed before any
GPU result was seen: the thresholds, the views (all digits of the three points) and the iteration limits.
The reference orbit code and the shader path did not exist when section 9 was written.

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

The deltas d are small numbers, so a `float` holds them. Only the reference orbit needs many digits.

## 4. Reference orbit on the CPU

- Number type: binary fixed point, 7 words of 32 bits. One word is the integer part, six are the fraction
  (192 bits, 57 decimal digits). Pure C#, no allocation in the orbit loop. It runs on WebGL (no threads needed).
- Precision needed at a width of 1e-32: 107 bits for the position plus the bits of the pixel grid. 192 bits leave
  more than 60 guard bits.
- The reference point is the view centre when the orbit is calculated. The orbit ends at the iteration limit N of
  the page, or when |Z|^2 > 65536. The orbit goes to the GPU as `float` pairs in an RGBA float texture
  (2048 texels for each row).
- The end test looks at |Re Z| and |Im Z| first (256 or more is an end). Only then it forms the squares, so
  no square is above 65536 and the 32 integer bits are sufficient. The last value of the orbit (the escaped
  one, up to 65538) is stored and never squared.
- The same orbit is used while the view centre is less than 2 view widths from the reference point and N is the
  same. The shader gets the offset (centre - reference point); the offset is calculated with many digits and
  then rounded.
- Cost: 3 multiplications of 224 bits for each iteration. Estimate: 1 to 3 ms for 10 000 iterations. The orbit is
  calculated in the same frame (no background work). The time is measured (section 10).

## 5. Deltas on the GPU and the exponent range

At a width of 1e-30 a pixel offset is about 1e-33 and its square is 1e-66. A `float` holds values from 1.2e-38
(2^-126) to 3.4e38 (just below 2^128). The deltas at 1e-30 are near the low limit, and their squares are below
it.

The shader therefore keeps the delta in a unit U that follows the view:

    d = U * s,    U = 2^(floor(log2(width)) + 24)        (a power of two: the scaling is exact)
    s(n+1) = (2 Z(n) + d(n)) s(n) + dc / U,    d(n) = U s(n)

- `dc / U` is about 2^-24 times the pixel position in the view: a normal `float`.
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
- The smallest view width of the page is 1e-32 where the perturbation path is available, and 1e-13 elsewhere.
- A deeper zoom needs an exponent that changes during the iteration (floating exponent). That is not part of
  this work.

Precision. The deltas have 24 bits. A rounding error of a delta is the same as a move of the pixel by
`error * view width`. With n iterations the move is between sqrt(n) * 6e-8 and n * 6e-8 view widths: 0.005 to
0.5 pixels of an 800 pixel view at n = 10 000, and less for smaller n. So some pixels on the edge between two
iteration counts get the count of the neighbour band. The bar in section 9 allows for that.

## 6. Glitches and rebasing

A glitch occurs when the orbit of the pixel comes much nearer to 0 than the reference orbit: z = Z + d cancels
and the `float` delta loses its digits. The shader finds that condition and corrects it in the same pass
(rebasing):

    after each iteration:  if max(|z.x|, |z.y|) < max(|d.x|, |d.y|)  or  the reference orbit has ended:
                               d = z  and the reference index goes back to 0     (Z(0) = 0, so z = Z(0) + d)

- The test uses the largest component, not the sum of squares: the squares of small numbers are 0 in a `float`.
- After a rebase by the first condition the delta is smaller than before, so the precision does not get worse.
- The reference orbit can end early (the centre escapes). A pixel that needs more iterations starts again at
  Z(0). There the new delta (z) can be larger than the old one, but not by much: the last reference value has
  |Z| > 256, so its largest component is above 256 / sqrt(2) = 181. The pixel has |z| <= 150, so a component
  of the old delta was already larger than 31.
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

## 8. View state, links and bookmarks

- The camera keeps the centre as an anchor with many digits plus a `double` offset. Above a width of 1e-9 the
  anchor is 0 and the values are the same as today.
- Gestures calculate in `double` relative to the anchor (pan and zoom steps are small numbers).
- A link writes `mx` and `my` as decimal numbers with the digits the view needs (width 1e-30: 37 digits). The
  key names and `v=1` do not change. A link of today has at most 17 digits and decodes to the same view.
  An older version of the app reads a new link and rounds the numbers.
- Bookmarks store the link text, so they keep the precision with no change of their file format.
- The tiled export uses the same reference orbit for all tiles; each tile gets its offset from the reference
  point.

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
   (0.31, 0.17) widths of the 1e-30 view. The reference orbit escapes in the middle of the iteration counts
   of the pixels (244 to 326): the first |Z| > 256 is Z(264), and the iteration count of the centre is 262
   for the radius 32. This is the test for the end of the reference orbit.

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
- Views that need more than about 4000 iterations. The largest iteration count in the 22 images is about
  3700 (about 3900 at 1e-32). The error model of section 5 and the list of N go to 10 000; that range is not
  measured.
- Images wider than 1024 pixels. By the model of section 5 the move of a pixel grows with its distance from
  the reference point: at the corner of a 16 384 pixel export with n = 5000 it is 0.05 pixels if the rounding
  errors are random (sqrt(n) * 6e-8 * 11 585 pixels), and 3.5 pixels in the worst case (n * 6e-8).
  This is reported, not tested.

The Unity tests keep a smaller copy of this check (64 x 64 pixels, reference counts stored in the repository),
so a later change cannot break it without a failed test.

## 10. Frame time

- Measure: time of a 1024 x 1024 draw with a synchronous read-back, median of 30 draws, in the editor in batch
  mode, on the same Mac, before (master) and after.
- Views: whole set (`float`, 500 iterations), Seahorse Valley at 1e-2 (`float`) and at 1e-6 (double-single).
- Bar: after <= before * 1.10 for each view (the Mac runs other builds; 10 % is the noise).
- Reported, without a bar: frame time of the perturbation path at 1e-15, 1e-20 and 1e-30, and the time of the
  reference orbit for N = 1000 and 10 000.

## 11. Pull requests

1. This document and the fixed-point numbers (with decimal text conversion).
2. Reference orbit, shader path, export tiles, the reference program and the 18 images.
3. Camera anchor, gestures, links, bookmarks, zoom limit, iteration limit of the GPU page.
4. Julia sets, if step 1 to 3 are clean.
