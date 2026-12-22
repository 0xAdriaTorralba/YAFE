#!/usr/bin/env python3
"""The acceptance bar of the deep zoom (docs/deep-zoom/DESIGN.md, section 9).

  bar.py views                         prints the 11 views of the bar (name, centre, width, pixels, N)
  bar.py references <reference> <dir>  runs the reference program for each view: <dir>/<view>.ref
  bar.py crosscheck <dir>              checks 1000 random pixels of each .ref file with Python integers
  bar.py compare <dir> <gpu dir>       compares <gpu dir>/<view>.r<radius>.gpu with the references: the measures
  bar.py fixtures <reference> <dir>    writes the 64 x 64 reference counts that the Unity tests use
                                       (<dir>/<view>.bytes; Assets/YAFE/Tests/GPU/Fixtures/DeepZoom)

With "high" as the last argument, a command uses the view of the measurement for high iteration counts
(section 13) and not the views of the bar: bar.py compare <dir> <gpu dir> high.

File formats (little endian).
  .ref  int32 width, int32 height, int32 N, then width * height int32 counts for the radius 2 (bottom row
        first), then the same for the radius 32. A count of N means: not escaped.
  .gpu  int32 width, int32 height, int32 N, then for each pixel (bottom row first) 4 float32:
        count, escaped (1 or 0), Re z, Im z of the last iteration.
"""
import os
import random
import struct
import subprocess
import sys

POINTS = {
    "minibrot": ("0.00000000000000056548912000782927956224304468", "1.000000000000000466324773730014453453107488357", 2000),
    "seahorse": ("-0.776610592599701856564039502552994749328170321", "0.134608961675028166056737270233057809541187496", 5000),
    "spiral": ("-0.101096363845622161025785445738312565463805443", "0.956286510809141500771096057730147435809833337", 500),
}
# Not a point of the bar: the measurement for high iteration counts (section 13).
HIGH_POINTS = {
    "valley": ("-0.761845310962800517750111210526890637684447309", "0.087562212010009698615732278380133032325322002", 10000),
}
RADII = (2, 32)


def views(pixels=512):
    """(name, point, x, y, width, pixels, N). The tiled view is 2 x 2 tiles of the given size."""
    result = []
    for point in ("minibrot", "seahorse", "spiral"):
        x, y, n = POINTS[point]
        for width in ("1e-15", "1e-20", "1e-30"):
            result.append(("%s_%s" % (point, width), point, x, y, width, pixels, n))
    x, y, n = POINTS["seahorse"]
    result.append(("seahorse_1e-32", "seahorse", x, y, "1e-32", pixels, n))
    x, y, n = POINTS["minibrot"]
    result.append(("minibrot_1e-30_tiled", "minibrot", x, y, "1e-30", 2 * pixels, n))
    return result


def high_views(pixels=512):
    """The view of section 13, in the form of views()."""
    x, y, n = HIGH_POINTS["valley"]
    return [("valley_1e-30", "valley", x, y, "1e-30", pixels, n)]


def read_ref(path):
    with open(path, "rb") as f:
        data = f.read()
    w, h, n = struct.unpack_from("<3i", data, 0)
    count = w * h
    r2 = struct.unpack_from("<%di" % count, data, 12)
    r32 = struct.unpack_from("<%di" % count, data, 12 + 4 * count)
    return w, h, n, {2: r2, 32: r32}


def read_gpu(path):
    with open(path, "rb") as f:
        data = f.read()
    w, h, n = struct.unpack_from("<3i", data, 0)
    values = struct.unpack_from("<%df" % (4 * w * h), data, 12)
    raw = data[12:]
    return w, h, n, values, raw


# ---------------------------------------------------------------- crosscheck

def to_fixed(text, bits):
    """Decimal text to round(value * 2^bits), with integers only."""
    text = text.strip().lower()
    negative = text.startswith("-")
    text = text.lstrip("+-")
    mantissa, _, exponent = text.partition("e")
    whole, _, fraction = mantissa.partition(".")
    exponent = int(exponent or "0") - len(fraction)
    number = int((whole + fraction) or "0")
    if exponent >= 0:
        value = (number * 10 ** exponent) << bits
    else:
        den = 10 ** (-exponent)
        value = ((number << (bits + 1)) // den + 1) >> 1
    return -value if negative else value


def python_counts(cx, cy, width, pixels, n, px, py, bits):
    """Counts of one pixel for the radius 2 and the radius 32. Fixed point with 'bits' fraction bits."""
    step_x = width * (2 * px + 1 - pixels)
    step_y = width * (2 * py + 1 - pixels)
    den = 2 * pixels
    # Rounded to the nearest (the C program cuts): the two programs do not round in the same way.
    x0 = cx + (2 * step_x + den) // (2 * den)
    y0 = cy + (2 * step_y + den) // (2 * den)
    limit2 = 4 << (2 * bits)
    limit32 = 1024 << (2 * bits)
    x = y = 0
    count2 = -1
    half = 1 << (bits - 1)
    for i in range(n):
        x, y = ((x * x - y * y + half) >> bits) + x0, ((2 * x * y + half) >> bits) + y0
        m = x * x + y * y
        if count2 < 0 and m > limit2:
            count2 = i
        if m > limit32:
            return (count2, i)
    return (n if count2 < 0 else count2, n)


def crosscheck(directory, samples=1000, bits=320, view_list=None):
    bad = 0
    for name, _, x, y, width, pixels, n in (view_list or views()):
        w, h, n_file, counts = read_ref(os.path.join(directory, name + ".ref"))
        assert (w, h, n_file) == (pixels, pixels, n), name
        rng = random.Random(name)
        cx, cy, vw = to_fixed(x, bits), to_fixed(y, bits), to_fixed(width, bits)
        differ = 0
        for _ in range(samples):
            px, py = rng.randrange(w), rng.randrange(h)
            c2, c32 = python_counts(cx, cy, vw, pixels, n, px, py, bits)
            if c2 != counts[2][py * w + px] or c32 != counts[32][py * w + px]:
                differ += 1
        print("%-24s %d pixels checked, %d differ" % (name, samples, differ))
        bad += differ
    return bad


# ---------------------------------------------------------------- measures

def largest_group(mask, w, h):
    """Size of the largest 4-connected group of True pixels."""
    seen = bytearray(w * h)
    best = 0
    for start in range(w * h):
        if not mask[start] or seen[start]:
            continue
        seen[start] = 1
        stack = [start]
        size = 0
        while stack:
            p = stack.pop()
            size += 1
            px = p % w
            for q, ok in ((p - 1, px > 0), (p + 1, px < w - 1), (p - w, p >= w), (p + w, p < w * (h - 1))):
                if ok and mask[q] and not seen[q]:
                    seen[q] = 1
                    stack.append(q)
        best = max(best, size)
    return best


def measure(ref_counts, n, gpu_values, gpu_raw, w, h):
    """The measures of section 9 for one image. Returns a dict."""
    total = w * h
    escaped_ref = same_escaped = inside_ref = same_inside = 0
    wrong = bytearray(total)
    for p in range(total):
        r = ref_counts[p]
        g_count = int(round(gpu_values[4 * p]))
        g_escaped = gpu_values[4 * p + 1] > 0.5
        if r < n:
            escaped_ref += 1
            if g_escaped and g_count == r:
                same_escaped += 1
            else:
                wrong[p] = 1
        else:
            inside_ref += 1
            if not g_escaped:
                same_inside += 1
            else:
                wrong[p] = 1
    pairs = same_z = 0
    for py in range(h):
        for px in range(w - 1):
            p = py * w + px
            if gpu_values[4 * p + 1] > 0.5 and gpu_values[4 * p + 5] > 0.5:
                pairs += 1
                # Bytes 8..16 of a pixel are Re z and Im z.
                if gpu_raw[16 * p + 8:16 * p + 16] == gpu_raw[16 * p + 24:16 * p + 32]:
                    same_z += 1
    m1a = 100.0 * same_escaped / escaped_ref if escaped_ref else 100.0
    m1b = 100.0 * same_inside / inside_ref if inside_ref else 100.0
    m2 = largest_group(wrong, w, h)
    m3 = 100.0 * same_z / pairs if pairs else 0.0
    return {
        "escaped": escaped_ref, "inside": inside_ref, "m1a": m1a, "m1b": m1b, "m2": m2, "m3": m3,
        "pass": m1a >= 99.0 and m1b >= 99.0 and m2 <= 32 and m3 <= 0.1,
    }


def compare(ref_dir, gpu_dir, view_list=None):
    failed = 0
    view_list = view_list or views()
    print("%-24s %6s %9s %9s %8s %8s %6s %7s  %s" % ("view", "radius", "escaped", "inside", "1a %", "1b %", "2 px", "3 %", "result"))
    for name, _, _, _, _, pixels, n in view_list:
        w, h, n_ref, counts = read_ref(os.path.join(ref_dir, name + ".ref"))
        for radius in RADII:
            path = os.path.join(gpu_dir, "%s.r%d.gpu" % (name, radius))
            if not os.path.exists(path):
                print("%-24s %6d  no GPU image: FAIL" % (name, radius))
                failed += 1
                continue
            gw, gh, gn, values, raw = read_gpu(path)
            if (gw, gh, gn) != (w, h, n_ref):
                print("%-24s %6d  size or N differ: FAIL" % (name, radius))
                failed += 1
                continue
            m = measure(counts[radius], n_ref, values, raw, w, h)
            print("%-24s %6d %9d %9d %8.3f %8.3f %6d %7.3f  %s" % (
                name, radius, m["escaped"], m["inside"], m["m1a"], m["m1b"], m["m2"], m["m3"], "pass" if m["pass"] else "FAIL"))
            failed += 0 if m["pass"] else 1
    print("RESULT %s (%d of %d images failed)" % ("PASS" if failed == 0 else "FAIL", failed, 2 * len(view_list)))
    return failed


# ---------------------------------------------------------------- main

def run_references(reference, directory, pixels, extension=".ref", threads="4", high=False):
    os.makedirs(directory, exist_ok=True)
    for name, _, x, y, width, size, n in (high_views(pixels) if high else views(pixels)):
        out = os.path.join(directory, name + extension)
        if os.path.exists(out):
            continue
        subprocess.run([reference, x, y, width, str(size), str(n), out + ".tmp", threads], check=True)
        os.replace(out + ".tmp", out)
        print("wrote", out, flush=True)


def main(argv):
    high = len(argv) >= 3 and argv[-1] == "high"
    if high:
        argv = argv[:-1]
    if len(argv) >= 2 and argv[1] == "views":
        for v in (high_views() if high else views()):
            print(" ".join(str(part) for part in (v[0], v[2], v[3], v[4], v[5], v[6])))
        return 0
    if len(argv) == 4 and argv[1] == "references":
        run_references(argv[2], argv[3], 512, high=high)
        return 0
    if len(argv) == 4 and argv[1] == "fixtures":
        run_references(argv[2], argv[3], 64, ".bytes", high=high)
        return 0
    if len(argv) == 3 and argv[1] == "crosscheck":
        return 1 if crosscheck(argv[2], view_list=high_views() if high else None) else 0
    if len(argv) == 4 and argv[1] == "compare":
        return 1 if compare(argv[2], argv[3], high_views() if high else None) else 0
    sys.stderr.write(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
