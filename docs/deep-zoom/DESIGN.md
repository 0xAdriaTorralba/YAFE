# Deep zoom with perturbation theory

Design of local issue #6. It was written before the code. The acceptance bar in section 9 was fixed before any
result was seen.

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
- The same orbit is used while the view centre is less than 2 view widths from the reference point and N is the
  same. The shader gets the offset (centre - reference point); the offset is calculated with many digits and
  then rounded.
- Cost: 3 multiplications of 224 bits for each iteration. Estimate: 1 to 3 ms for 10 000 iterations. The orbit is
  calculated in the same frame (no background work). The time is measured (section 10).

## 5. Deltas on the GPU and the exponent range

At a width of 1e-30 a pixel offset is about 1e-33 and its square is 1e-66. A `float` holds values from 1.2e-38
(2^-126) to 3.4e38 (2^127). The deltas at 1e-30 are near the low limit, and their squares are below it.

The shader therefore keeps the delta in a unit U that follows the view:

    d = U * s,    U = 2^(floor(log2(width)) + 24)        (a power of two: the scaling is exact)
    s(n+1) = 2 Z(n) s(n) + (U s(n)) s(n) + dc / U

- `dc / U` is about 2^-24 times the pixel position in the view: a normal `float`.
- No square of a small number is formed. `U s` is the delta itself; its product with `s` is d^2 / U.
- Before each iteration |d| <= |z| (see rebasing) and |z| <= 150 (largest escape threshold of the page).
  The largest value is s = (2 * 256 * 212 + 2 * 150^2) / U, about 2^17.2 / U.
- At the smallest width of 1e-32, U = 2^-83: s stays below 2^101, and the smallest pixel offset is
  1.5e-37 = 2^-122. Both are inside the `float` range. The limit of this method is a width of about 1e-33.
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
- After a rebase the delta is never larger than before, so the precision does not get worse.
- The reference orbit can end early (the centre escapes). A pixel that needs more iterations starts again at
  Z(0). At that moment its delta is as large as z, so no digit is lost.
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

Images: Mandelbrot plane, 512 x 512 pixels, at 3 points and at view widths of 1e-15, 1e-20 and 1e-30 for each
point (9 views). Each view is tested with the escape radius 2 and with 32 (18 images).

Points. A script finds them without the GPU, from the independent calculation only:

1. A small copy of the set (minibrot) that is 1e-31 to 1e-30 wide. This is the classic place for glitches.
2. A point on the edge of the set in Seahorse Valley.
3. A point on the edge of the set in another region (Elephant Valley or the top spiral).

The iteration limit N of a point is the smallest of 500, 1000, 2000, 3000, 5000, 10 000 for which at least
99.5 % of the pixels that escape in 10 000 iterations at 1e-30 escape in N iterations.

Reference. A separate program in C with GMP integers (256 bit fixed point) calculates z = z^2 + c for the
centre of each pixel and counts the iterations before |z| > radius. It shares no code with the app. A second
script in Python integers checks 1000 random pixels of each image against it.

A GPU image passes when all of these are true:

| # | Measure | Threshold |
|---|---|---|
| 1 | Pixels with the same result as the reference (same count, same escaped / not escaped) | >= 99.0 % |
| 2 | Largest 4-connected group of pixels with another result (a glitch is such a group) | <= 32 pixels |
| 3 | Large pixels: horizontal pairs of escaped neighbours whose final z is bit-identical | <= 0.1 % of the pairs |

The work passes when the 18 images pass. If an image fails, the code changes, not the thresholds.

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
