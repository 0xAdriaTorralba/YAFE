#!/usr/bin/env python3
"""Find the three test points of the deep zoom acceptance bar (docs/deep-zoom/DESIGN.md, section 9), and the
point of the measurement for high iteration counts (section 13).

The script uses only decimal arithmetic of the Python standard library. It does not use the app or the GPU.

  1. minibrot   A small copy of the set, 1e-31 to 1e-30 wide, near the Misiurewicz point c = i.
                The view centre is not the nucleus: it is a point outside the copy, so the reference orbit
                of the app escapes while pixels in the copy do not.
  2. seahorse   A Misiurewicz point in Seahorse Valley (the reference orbit never escapes).
  3. spiral     The branch point of the top spiral (a Misiurewicz point), with the view centre moved by
                (0.31, 0.17) view widths of the 1e-30 view, so the reference orbit escapes.
  4. valley     Not a point of the bar (section 13). A Misiurewicz point in Seahorse Valley nearer to the cusp
                at -0.75 than point 2: its cycle pushes the orbit away more slowly, so the pixels of a 1e-30
                view need more than 8000 iterations.

Use:  points.py            prints the points as JSON
"""
import json
import sys
from decimal import Decimal as D, getcontext

getcontext().prec = 130
DIGITS = 45  # decimal places of a printed centre: 1e-45 is far below a pixel of the 1e-30 view (2e-33)


def add(a, b):
    return (a[0] + b[0], a[1] + b[1])


def sub(a, b):
    return (a[0] - b[0], a[1] - b[1])


def mul(a, b):
    return (a[0] * b[0] - a[1] * b[1], a[0] * b[1] + a[1] * b[0])


def div(a, b):
    den = b[0] * b[0] + b[1] * b[1]
    return ((a[0] * b[0] + a[1] * b[1]) / den, (a[1] * b[0] - a[0] * b[1]) / den)


def norm(a):
    return (a[0] * a[0] + a[1] * a[1]).sqrt()


ZERO = (D(0), D(0))
ONE = (D(1), D(0))
TWO = (D(2), D(0))


def orbit_with_derivative(c, count):
    """z(count) and dz(count)/dc for z(0) = 0."""
    z, dz = ZERO, ZERO
    for _ in range(count):
        dz = add(mul(mul(TWO, z), dz), ONE)
        z = add(mul(z, z), c)
    return z, dz


def nucleus(c, period):
    """Newton's method for z(period) = 0."""
    for _ in range(300):
        z, dz = orbit_with_derivative(c, period)
        step = div(z, dz)
        c = sub(c, step)
        if norm(step) < D(10) ** -110:
            return c
    raise SystemExit("no nucleus of period %d" % period)


def minibrot_size(c, period):
    """Size of the copy of the set with this nucleus: the copy is about nucleus + size * (the whole set)."""
    z, l, b = ZERO, ONE, ONE
    for _ in range(1, period):
        z = add(mul(z, z), c)
        l = mul(mul(TWO, z), l)
        b = add(b, div(ONE, l))
    return div(ONE, mul(b, mul(l, l)))


def misiurewicz(c, preperiod, period):
    """Newton's method for z(preperiod + period) = z(preperiod)."""
    for _ in range(300):
        z1, d1 = orbit_with_derivative(c, preperiod)
        z2, d2 = orbit_with_derivative(c, preperiod + period)
        step = div(sub(z2, z1), sub(d2, d1))
        c = sub(c, step)
        if norm(step) < D(10) ** -110:
            return c
    raise SystemExit("no Misiurewicz point (%d, %d)" % (preperiod, period))


def strict_preperiod(c, period, limit=64):
    """Smallest k with z(k + period) = z(k). It is > 0 for a Misiurewicz point."""
    z = [ZERO]
    for _ in range(limit + period):
        z.append(add(mul(z[-1], z[-1]), c))
    for k in range(limit):
        if norm(sub(z[k + period], z[k])) < D(10) ** -90:
            return k
    return -1


def text(value):
    q = value.quantize(D(1).scaleb(-DIGITS))
    s = format(q, "f")
    if "." in s:
        s = s.rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


def main():
    points = []

    # 1. Minibrot near c = i. The copies of period p come nearer to i when p increases, and they get smaller.
    tip = (D(0), D(1))
    best = None
    for period in range(4, 120):
        try:
            c = nucleus(tip, period)
        except (SystemExit, ZeroDivisionError, ArithmeticError):
            continue
        if strict_preperiod(c, period, 1) != 0:
            continue
        if any(norm(orbit_with_derivative(c, k)[0]) < D(10) ** -90 for k in range(1, period) if period % k == 0):
            continue  # the true period is a divisor
        size = minibrot_size(c, period)
        width = D("2.25") * norm(size)  # the whole set is 2.25 wide (from -2 to 0.25)
        if D("1e-31") <= width <= D("1e-30") and (best is None or width > best[3]):
            best = (period, c, size, width)
    if best is None:
        raise SystemExit("no minibrot of the necessary size near c = i")
    period, c, size, width = best
    # A point outside the copy: -0.75 + 0.45i in the coordinates of the copy (above Seahorse Valley of the copy).
    centre = add(c, mul(size, (D("-0.75"), D("0.45"))))
    points.append({
        "name": "minibrot",
        "x": text(centre[0]), "y": text(centre[1]),
        "note": "copy of period %d near c = i, %.3e wide; nucleus %s %s; the centre is outside the copy"
                % (period, width, text(c[0]), text(c[1])),
    })

    # 2. Seahorse Valley: a Misiurewicz point with preperiod 23 and period 2 (Newton's method from the seed).
    seed = (D("-0.77568377"), D("0.13646737"))
    c = misiurewicz(seed, 23, 2)
    k = strict_preperiod(c, 2)
    if norm(sub(c, seed)) > D("1e-2") or k < 1:
        raise SystemExit("the Seahorse Valley point did not converge (preperiod %d)" % k)
    points.append({
        "name": "seahorse",
        "x": text(c[0]), "y": text(c[1]),
        "note": "Misiurewicz point, preperiod %d, period 2" % k,
    })

    # 3. Top spiral: the branch point of the 1/3 limb (period 1), moved a little.
    seed = (D("-0.1011"), D("0.9563"))
    c = misiurewicz(seed, 4, 1)
    k = strict_preperiod(c, 1)
    if norm(sub(c, seed)) > D("1e-3") or k < 1:
        raise SystemExit("the top spiral point did not converge (preperiod %d)" % k)
    centre = add(c, (D("0.31e-30"), D("0.17e-30")))
    points.append({
        "name": "spiral",
        "x": text(centre[0]), "y": text(centre[1]),
        "note": "Misiurewicz point %s %s (preperiod %d, period 1) + (0.31e-30, 0.17e-30)" % (text(c[0]), text(c[1]), k),
    })

    # 4. Seahorse Valley, nearer to the cusp: preperiod 39 and period 2 (Newton's method from the seed).
    #    The point must reach the cycle of period 2 (multiplier 4 (c + 1), a little above 1 in size), not the
    #    fixed point.
    seed = (D("-0.761845310963"), D("0.087562212010"))
    c = misiurewicz(seed, 39, 2)
    k = strict_preperiod(c, 2)
    z = ZERO
    for _ in range(k):
        z = add(mul(z, z), c)
    if norm(sub(c, seed)) > D("1e-9") or k < 1 or norm(sub(add(mul(z, z), c), z)) < D("1e-3"):
        raise SystemExit("the second Seahorse Valley point did not converge (preperiod %d)" % k)
    points.append({
        "name": "valley",
        "x": text(c[0]), "y": text(c[1]),
        "note": "not in the bar (section 13): Misiurewicz point, preperiod %d, period 2" % k,
    })

    json.dump(points, sys.stdout, indent=2)
    sys.stdout.write("\n")


if __name__ == "__main__":
    main()
