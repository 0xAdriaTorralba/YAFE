#!/usr/bin/env python3
"""The acceptance bars of the deep zoom (docs/deep-zoom/DESIGN.md, sections 9 and 15).

  bar.py views                         prints the 11 views of the bar (name, centre, width, pixels, N; a view of
                                       a Julia set also has its seed)
  bar.py references <reference> <dir>  runs the reference program for each view: <dir>/<view>.ref
  bar.py crosscheck <dir>              checks 1000 random pixels of each .ref file with Python integers
  bar.py compare <dir> <gpu dir>       compares <gpu dir>/<view>.r<radius>.gpu with the references: the measures
  bar.py fixtures <reference> <dir>    writes the 64 x 64 reference counts that the Unity tests use
                                       (<dir>/<view>.bytes; Assets/YAFE/Tests/GPU/Fixtures/DeepZoom)
  bar.py model <shader_model> <dir> [pixels] [option ...]
                                       runs the model of the shader loop (shader_model.c) for each view and
                                       radius: <dir>/<view>.r<radius>.gpu, the format of the GPU images.
                                       The options go to the model (unit=-83, denormals=0, direct=1, ...).
  bar.py skip <shader_model> <reference> <dir> [pixels] [option ...]
                                       the check of the skip of iterations (section 16), without a GPU: for the 11
                                       views of the bar and the view of section 13, the counts of the model
                                       without and with the skip against the reference program. 64 pixels and
                                       series=16 without the arguments. One core.

With "high" as the last argument, a command uses the view of the measurement for high iteration counts
(section 13) and not the views of the bar: bar.py compare <dir> <gpu dir> high.
With "julia" as the last argument, a command uses the views of the bar of the Julia sets (section 15).

File formats (little endian).
  .ref  int32 width, int32 height, int32 N, then width * height int32 counts for the radius 2 (bottom row
        first), then the same for the radius 32. A count of N means: not escaped.
        A view of a Julia set has marks: a count c is stored as -1 - c when the reference gives another count
        after a move of the pixel by 1e-12 of the view width (left, right, down or up). Measure 1a does not
        use the marked pixels (section 15). The reference program is run 5 times for such a view; the counts
        of the first run stay in <view>.base.
  .gpu  int32 width, int32 height, int32 N, then for each pixel (bottom row first) 4 float32:
        count, escaped (1 or 0), Re z, Im z of the last iteration.
"""
import os
import random
import struct
import subprocess
import sys
from decimal import Decimal, getcontext

getcontext().prec = 120

POINTS = {
    "minibrot": ("0.00000000000000056548912000782927956224304468", "1.000000000000000466324773730014453453107488357", 2000),
    "seahorse": ("-0.776610592599701856564039502552994749328170321", "0.134608961675028166056737270233057809541187496", 5000),
    "spiral": ("-0.101096363845622161025785445738312565463805443", "0.956286510809141500771096057730147435809833337", 500),
}
# Not a point of the bar: the measurement for high iteration counts (section 13).
HIGH_POINTS = {
    "valley": ("-0.761845310962800517750111210526890637684447309", "0.087562212010009698615732278380133032325322002", 10000),
}
# The bar of the Julia sets (section 15). Scripts/deepzoom/julia_points.py prints the seeds and the points.
# A seed is the exact value of a pair of 32 bit floats, as the app has it.
JULIA_SEEDS = {
    "rabbit": ("-0.123000003397464752197265625", "0.74500000476837158203125"),
    "dendrite": ("0", "1"),
    "dust": ("-0.800000011920928955078125", "0.15600000321865081787109375"),
}
JULIA_POINTS = {
    "rabbit": ("-0.276581952411925609150890492026361004989525305", "0.479666056141617695810787904054194361718951343", 1000),
    "dendrite": ("-0.300242590220120419158909820749211388548532819", "0.624810533843826586879604447443021444005234456", 500),
    "dust": ("-0.527503124528051084621402242574265630187838625", "0.075912179483787049024250523609901044905564183", 5000),
    # The point sqrt(-i) of the dendrite (its image is the critical point 0), moved by (0.31, 0.17) widths
    # of the 1e-20 view.
    "fold": ("0.707106781186547524403944362104849039284835938", "-0.707106781186547524399144362104849039284835938", 500),
}
RADII = (2, 32)
# Julia sets: the move of a pixel, in view widths, that must not change its count (section 15).
MOVE = "1e-12"


def views(pixels=512):
    """(name, point, x, y, width, pixels, N, seed). The tiled view is 2 x 2 tiles of the given size.
    The seed is None for a view of the Mandelbrot plane, and (seed x, seed y) for a view of a Julia set."""
    result = []
    for point in ("minibrot", "seahorse", "spiral"):
        x, y, n = POINTS[point]
        for width in ("1e-15", "1e-20", "1e-30"):
            result.append(("%s_%s" % (point, width), point, x, y, width, pixels, n, None))
    x, y, n = POINTS["seahorse"]
    result.append(("seahorse_1e-32", "seahorse", x, y, "1e-32", pixels, n, None))
    x, y, n = POINTS["minibrot"]
    result.append(("minibrot_1e-30_tiled", "minibrot", x, y, "1e-30", 2 * pixels, n, None))
    return result


def high_views(pixels=512):
    """The view of section 13, in the form of views()."""
    x, y, n = HIGH_POINTS["valley"]
    return [("valley_1e-30", "valley", x, y, "1e-30", pixels, n, None)]


def julia_views(pixels=512):
    """The views of section 15, in the form of views()."""
    result = []
    for point in ("rabbit", "dendrite", "dust"):
        x, y, n = JULIA_POINTS[point]
        for width in ("1e-15", "1e-20", "1e-30"):
            result.append(("%s_%s" % (point, width), point, x, y, width, pixels, n, JULIA_SEEDS[point]))
    x, y, n = JULIA_POINTS["dust"]
    result.append(("dust_1e-32", "dust", x, y, "1e-32", pixels, n, JULIA_SEEDS["dust"]))
    x, y, n = JULIA_POINTS["rabbit"]
    result.append(("rabbit_1e-30_tiled", "rabbit", x, y, "1e-30", 2 * pixels, n, JULIA_SEEDS["rabbit"]))
    x, y, n = JULIA_POINTS["fold"]
    for width in ("1e-15", "1e-20"):
        result.append(("fold_%s" % width, "fold", x, y, width, pixels, n, JULIA_SEEDS["dendrite"]))
    return result


def read_marked(path):
    """(width, height, N, counts, stable). counts[radius] has the counts without the marks;
    stable[radius][p] is 0 for a marked pixel and 1 for the others."""
    with open(path, "rb") as f:
        data = f.read()
    w, h, n = struct.unpack_from("<3i", data, 0)
    count = w * h
    counts, stable = {}, {}
    for i, radius in enumerate(RADII):
        stored = struct.unpack_from("<%di" % count, data, 12 + 4 * count * i)
        counts[radius] = tuple(-1 - c if c < 0 else c for c in stored)
        stable[radius] = bytearray(0 if c < 0 else 1 for c in stored)
    return w, h, n, counts, stable


def read_ref(path):
    return read_marked(path)[:4]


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


def python_counts(cx, cy, width, pixels, n, px, py, bits, seed=None):
    """Counts of one pixel for the radius 2 and the radius 32. Fixed point with 'bits' fraction bits.
    seed: None for the Mandelbrot plane, or the fixed point pair (seed x, seed y) of a Julia set."""
    step_x = width * (2 * px + 1 - pixels)
    step_y = width * (2 * py + 1 - pixels)
    den = 2 * pixels
    # Rounded to the nearest (the C program cuts): the two programs do not round in the same way.
    x0 = cx + (2 * step_x + den) // (2 * den)
    y0 = cy + (2 * step_y + den) // (2 * den)
    limit2 = 4 << (2 * bits)
    limit32 = 1024 << (2 * bits)
    x = y = 0
    if seed is not None:
        # Julia plane: z starts at the pixel and c is the seed.
        x, y = x0, y0
        x0, y0 = seed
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
    for name, _, x, y, width, pixels, n, seed in (view_list or views()):
        w, h, n_file, counts = read_ref(os.path.join(directory, name + ".ref"))
        assert (w, h, n_file) == (pixels, pixels, n), name
        rng = random.Random(name)
        cx, cy, vw = to_fixed(x, bits), to_fixed(y, bits), to_fixed(width, bits)
        fixed_seed = (to_fixed(seed[0], bits), to_fixed(seed[1], bits)) if seed else None
        differ = 0
        for _ in range(samples):
            px, py = rng.randrange(w), rng.randrange(h)
            c2, c32 = python_counts(cx, cy, vw, pixels, n, px, py, bits, fixed_seed)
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


def measure(ref_counts, n, gpu_values, gpu_raw, w, h, stable=None):
    """The measures of section 9 for one image. Returns a dict.
    stable: None, or a 0 for each pixel that measure 1a does not use (section 15). Measures 1b, 2 and 3 use
    all the pixels. "m1a_all" is measure 1a with all the pixels; it has no threshold."""
    total = w * h
    escaped_ref = same_escaped = inside_ref = same_inside = 0
    escaped_stable = same_stable = 0
    wrong = bytearray(total)
    for p in range(total):
        r = ref_counts[p]
        g_count = int(round(gpu_values[4 * p]))
        g_escaped = gpu_values[4 * p + 1] > 0.5
        if r < n:
            escaped_ref += 1
            use = stable is None or stable[p]
            escaped_stable += 1 if use else 0
            if g_escaped and g_count == r:
                same_escaped += 1
                same_stable += 1 if use else 0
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
    m1a = 100.0 * same_stable / escaped_stable if escaped_stable else 100.0
    m1a_all = 100.0 * same_escaped / escaped_ref if escaped_ref else 100.0
    m1b = 100.0 * same_inside / inside_ref if inside_ref else 100.0
    m2 = largest_group(wrong, w, h)
    m3 = 100.0 * same_z / pairs if pairs else 0.0
    return {
        "escaped": escaped_ref, "inside": inside_ref, "m1a": m1a, "m1b": m1b, "m2": m2, "m3": m3,
        "marked": total - sum(stable) if stable is not None else 0, "m1a_all": m1a_all,
        "pass": m1a >= 99.0 and m1b >= 99.0 and m2 <= 32 and m3 <= 0.1,
    }


def compare(ref_dir, gpu_dir, view_list=None):
    failed = 0
    view_list = view_list or views()
    print("%-24s %6s %9s %9s %8s %8s %6s %7s  %-6s %7s %8s" % (
        "view", "radius", "escaped", "inside", "1a %", "1b %", "2 px", "3 %", "result", "marked", "1a all %"))
    for name, _, _, _, _, pixels, n, _ in view_list:
        w, h, n_ref, counts, stable = read_marked(os.path.join(ref_dir, name + ".ref"))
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
            m = measure(counts[radius], n_ref, values, raw, w, h, stable[radius])
            print("%-24s %6d %9d %9d %8.3f %8.3f %6d %7.3f  %-6s %7d %8.3f" % (
                name, radius, m["escaped"], m["inside"], m["m1a"], m["m1b"], m["m2"], m["m3"],
                "pass" if m["pass"] else "FAIL", m["marked"], m["m1a_all"]))
            failed += 0 if m["pass"] else 1
    print("RESULT %s (%d of %d images failed)" % ("PASS" if failed == 0 else "FAIL", failed, 2 * len(view_list)))
    return failed


# ---------------------------------------------------------------- main

def moved(text, width, steps):
    """The decimal text of text + steps * MOVE * width."""
    return format(Decimal(text) + steps * Decimal(MOVE) * Decimal(width), "f")


def run_references(reference, directory, view_list, extension=".ref", threads="4"):
    os.makedirs(directory, exist_ok=True)
    for name, _, x, y, width, size, n, seed in view_list:
        out = os.path.join(directory, name + extension)
        if os.path.exists(out):
            continue
        if not seed:
            subprocess.run([reference, x, y, width, str(size), str(n), out + ".tmp", threads], check=True)
            os.replace(out + ".tmp", out)
            print("wrote", out, flush=True)
            continue
        # A view of a Julia set: the counts, then the counts of the 4 moved views for the marks.
        plane = ["julia", seed[0], seed[1]]
        base = os.path.join(directory, name + ".base")
        if not os.path.exists(base):
            subprocess.run([reference] + plane + [x, y, width, str(size), str(n), base + ".tmp", threads], check=True)
            os.replace(base + ".tmp", base)
        with open(base, "rb") as f:
            data = f.read()
        total = 2 * size * size
        counts = list(struct.unpack_from("<%di" % total, data, 12))
        marked = bytearray(total)
        for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1)):
            subprocess.run([reference] + plane + [moved(x, width, dx), moved(y, width, dy), width, str(size), str(n),
                                                  out + ".tmp", threads], check=True)
            with open(out + ".tmp", "rb") as f:
                other = struct.unpack_from("<%di" % total, f.read(), 12)
            for p in range(total):
                if other[p] != counts[p]:
                    marked[p] = 1
        with open(out + ".tmp", "wb") as f:
            f.write(data[:12])
            f.write(struct.pack("<%di" % total, *(-1 - c if marked[p] else c for p, c in enumerate(counts))))
        os.replace(out + ".tmp", out)
        print("wrote %s (%d marks for the radius 2, %d for the radius 32)" % (
            out, sum(marked[:total // 2]), sum(marked[total // 2:])), flush=True)


def run_model(model, directory, view_list, options):
    os.makedirs(directory, exist_ok=True)
    for name, _, x, y, width, size, n, seed in view_list:
        plane = ["julia", seed[0], seed[1]] if seed else []
        for radius in RADII:
            out = os.path.join(directory, "%s.r%d.gpu" % (name, radius))
            done = subprocess.run([model] + plane + [x, y, width, str(size), str(n), str(radius), out] + options,
                                  check=True, capture_output=True, text=True)
            print("%s r%d: %s" % (name, radius, done.stderr.strip()), flush=True)


def skip_check(model, reference, directory, pixels, options):
    """Section 16, bar 6: each view and radius without the skip and with it, against the reference."""
    view_list = views(pixels) + high_views(pixels)
    run_references(reference, directory, view_list, threads="1")
    print("%-22s %3s | %8s %8s %6s %5s | %8s %8s %6s %5s | %7s | %6s %8s %8s %8s %8s  %s" % (
        "view", "r", "1a %", "1b %", "2 px", "wrong", "1a %", "1b %", "2 px", "wrong", "changed",
        "skip", "iterat.", "passes", "8x8 bef.", "8x8 aft.", "result"))
    failed = 0
    for name, _, x, y, width, size, n, _ in view_list:
        w, h, _, counts, _ = read_marked(os.path.join(directory, name + ".ref"))
        for radius in RADII:
            found = []
            for extra in ([], options):
                out = os.path.join(directory, "model.gpu")
                done = subprocess.run([model, x, y, width, str(size), str(n), str(radius), out, "threads=1"] + extra,
                                      check=True, capture_output=True, text=True)
                _, _, _, values, raw = read_gpu(out)
                m = measure(counts[radius], n, values, raw, w, h)
                m["counts"] = values[0::4]
                m["wrong"] = sum(1 for p in range(w * h) if int(values[4 * p]) != counts[radius][p])
                line = done.stderr
                m["numbers"] = [float(line.split(key)[1].split(";")[0].split(",")[0]) for key in (
                    "iterations of a pixel:", "passes of the loop:", "largest of 8 x 8 pixels:")]
                m["skip"] = line.split("skip ")[1].split(",")[0] if "skip " in line else "-"
                found.append(m)
            a, b = found
            changed = sum(1 for p, q in zip(a["counts"], b["counts"]) if p != q)
            good = b["wrong"] <= a["wrong"] + 0.001 * w * h and all(
                ok(b) or not ok(a) for ok in (lambda m: m["m1a"] >= 99.0, lambda m: m["m1b"] >= 99.0, lambda m: m["m2"] <= 32))
            failed += 0 if good else 1
            print("%-22s %3d | %8.3f %8.3f %6d %5d | %8.3f %8.3f %6d %5d | %7d | %6s %8.1f %8.1f %8.1f %8.1f  %s" % (
                name, radius, a["m1a"], a["m1b"], a["m2"], a["wrong"], b["m1a"], b["m1b"], b["m2"], b["wrong"], changed,
                b["skip"], b["numbers"][0], b["numbers"][1], a["numbers"][2], b["numbers"][2], "pass" if good else "FAIL"),
                flush=True)
    print("RESULT %s (%d of %d images failed)" % ("PASS" if failed == 0 else "FAIL", failed, 2 * len(view_list)))
    return failed


def main(argv):
    select = views
    if len(argv) >= 3 and argv[-1] in ("high", "julia"):
        select = high_views if argv[-1] == "high" else julia_views
        argv = argv[:-1]
    if len(argv) >= 2 and argv[1] == "views":
        # A view of a Julia set has two more parts: the seed.
        for v in select():
            print(" ".join(str(part) for part in (v[0], v[2], v[3], v[4], v[5], v[6]) + (v[7] or ())))
        return 0
    if len(argv) == 4 and argv[1] == "references":
        run_references(argv[2], argv[3], select(512))
        return 0
    if len(argv) == 4 and argv[1] == "fixtures":
        run_references(argv[2], argv[3], select(64), ".bytes")
        return 0
    if len(argv) >= 4 and argv[1] == "model":
        pixels = int(argv[4]) if len(argv) > 4 and argv[4].isdigit() else 512
        run_model(argv[2], argv[3], select(pixels), [a for a in argv[4:] if not a.isdigit()])
        return 0
    if len(argv) >= 5 and argv[1] == "skip":
        pixels = int(argv[5]) if len(argv) > 5 and argv[5].isdigit() else 64
        options = [a for a in argv[5:] if not a.isdigit()] or ["series=16"]
        return 1 if skip_check(argv[2], argv[3], argv[4], pixels, options) else 0
    if len(argv) == 3 and argv[1] == "crosscheck":
        return 1 if crosscheck(argv[2], view_list=select()) else 0
    if len(argv) == 4 and argv[1] == "compare":
        return 1 if compare(argv[2], argv[3], select()) else 0
    sys.stderr.write(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
