#!/usr/bin/env python3
"""Find the test points of the acceptance bar of the deep zoom of Julia sets (docs/deep-zoom/DESIGN.md, section 15).

The script uses only decimal arithmetic of the Python standard library. It does not use the app or the GPU.

The seed c of a view of the app is a pair of 32 bit floats, so each seed here is the exact decimal value of such
a pair. The three seeds have the three kinds of orbit of the critical point 0:

  rabbit    c = -0.123 + 0.745i   0 goes to an attracting cycle of period 3: the set has an interior.
  dendrite  c = i                 0 goes to a repelling cycle (0, i, -1 + i, -i, -1 + i, ...): the set has no
                                  interior, and 0 is a point of the set.
  dust      c = -0.8 + 0.156i     0 escapes (the first |z| > 2 is z(222)): the set is a dust of points, with spirals.
                                  This is the seed of the first view of the app.

The centre of the views of a seed is its fixed point alpha = (1 - sqrt(1 - 4c)) / 2, moved by (0.31, 0.17) widths
of the 1e-30 view. Alpha is a point of the Julia set (it repels), and the set turns around it:

  rabbit    multiplier 1.107 at 120 degrees: three parts of the interior meet at alpha.
  dendrite  multiplier 1.386 at 116 degrees: three branches meet at alpha.
  dust      multiplier 1.066 at 172 degrees: a spiral with two arms. The slowest of the three.

One more point, for the rule that uses the orbit of 0:

  fold      c = i, the point sqrt(-i) = (1 - i) / sqrt(2), moved by (0.31, 0.17) widths of the 1e-20 view.
            The first iteration sends sqrt(-i) to the critical point 0, and the second iteration squares the
            distance from 0: after two iterations a 1e-20 view is a 4e-40 view around c. The point sqrt(-i)
            is in the view but not at its centre, so the orbit of the centre does not go through 0.

Use:  julia_points.py            prints the seeds and the points as JSON
"""
import json
import struct
import sys
from decimal import Decimal as D, getcontext

getcontext().prec = 130
DIGITS = 45  # decimal places of a printed centre: 1e-45 is far below a pixel of the 1e-30 view (2e-33)

SEEDS = {"rabbit": ("-0.123", "0.745"), "dendrite": ("0", "1"), "dust": ("-0.8", "0.156")}
SHIFT = (D("0.31"), D("0.17"))


def float32(text):
    """The exact value of the 32 bit float that is nearest to the decimal text."""
    return D(struct.unpack("<f", struct.pack("<f", float(text)))[0])


def mul(a, b):
    return (a[0] * b[0] - a[1] * b[1], a[0] * b[1] + a[1] * b[0])


def div(a, b):
    den = b[0] * b[0] + b[1] * b[1]
    return ((a[0] * b[0] + a[1] * b[1]) / den, (a[1] * b[0] - a[0] * b[1]) / den)


def norm(a):
    return (a[0] * a[0] + a[1] * a[1]).sqrt()


def sqrt(a):
    """The square root with the real part >= 0."""
    r = norm(a)
    re = ((r + a[0]) / 2).sqrt()
    im = ((r - a[0]) / 2).sqrt()
    return (re, -im if a[1] < 0 else im)


def alpha(c):
    """The fixed point (1 - sqrt(1 - 4c)) / 2, then Newton's method on z^2 - z + c = 0."""
    root = sqrt((1 - 4 * c[0], -4 * c[1]))
    z = ((1 - root[0]) / 2, -root[1] / 2)
    for _ in range(8):
        f = mul(z, z)
        f = (f[0] - z[0] + c[0], f[1] - z[1] + c[1])
        step = div(f, (2 * z[0] - 1, 2 * z[1]))
        z = (z[0] - step[0], z[1] - step[1])
    f = mul(z, z)
    assert norm((f[0] - z[0] + c[0], f[1] - z[1] + c[1])) < D(10) ** -120
    return z


def text(v, digits=DIGITS):
    return format(v.quantize(D(1).scaleb(-digits)), "f")


def exact(v):
    """All the digits of an exact decimal number (a float has a finite decimal text)."""
    t = format(v, "f")
    return t.rstrip("0").rstrip(".") if "." in t else t


def main():
    out = {}
    for name, (sx, sy) in SEEDS.items():
        c = (float32(sx), float32(sy))
        a = alpha(c)
        multiplier = (2 * a[0], 2 * a[1])
        shift = (SHIFT[0] * D("1e-30"), SHIFT[1] * D("1e-30"))
        out[name] = {
            "seed_x": exact(c[0]), "seed_y": exact(c[1]),
            "alpha_x": text(a[0]), "alpha_y": text(a[1]),
            "multiplier": float(norm(multiplier)),
            "x": text(a[0] + shift[0]), "y": text(a[1] + shift[1]),
        }
    c = (float32("0"), float32("1"))
    root = sqrt((D(0), D(-1)))
    square = mul(root, root)
    assert norm((square[0], square[1] + 1)) < D(10) ** -120
    out["fold"] = {
        "seed_x": exact(c[0]), "seed_y": exact(c[1]),
        "root_x": text(root[0]), "root_y": text(root[1]),
        "x": text(root[0] + SHIFT[0] * D("1e-20")), "y": text(root[1] + SHIFT[1] * D("1e-20")),
    }
    json.dump(out, sys.stdout, indent=2)
    sys.stdout.write("\n")
    return 0


if __name__ == "__main__":
    sys.exit(main())
