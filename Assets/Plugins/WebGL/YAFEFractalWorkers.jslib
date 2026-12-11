// YAFE: multithreaded CPU fractal rendering for WebGL builds with JavaScript Web Workers.
//
// Unity 2021.3 does not run managed (C#) threads on WebGL, so the C# side
// (Assets/YAFE/Compute/WebWorkerRenderer.cs) posts a job here. This file splits the image into row
// bands, hands the bands to a pool of navigator.hardwareConcurrency workers, gets each band back as a
// transferable ArrayBuffer and assembles the RGBA32 image (bottom row first, the Texture2D raw layout).
// C# polls the progress every frame and copies the finished buffer into a byte[] through HEAPU8.
// No SharedArrayBuffer is used, so no COOP/COEP headers are needed (GitHub Pages works).
// The workers are created from a Blob URL, so the build needs no extra hosted file.
//
// Progressive render: a job is a list of passes with block sizes such as 8, 4, 2, 1 (the steps of
// Assets/YAFE/Compute/ProgressivePlan.cs). The pass with step s evaluates the pixels whose x and y are
// multiples of s, minus the pixels an earlier pass evaluated; a worker returns only those colours and
// this file paints each one as a block of s x s pixels centred on its pixel. Every pixel is evaluated one
// time at its own coordinate, so the image after the last pass (step 1) equals a one-pass render.
// C# copies the coarse image as soon as the first pass is complete (YAFE_Workers_CopyImage).
//
// The worker kernel below is a JS port of Assets/YAFE/Compute/FractalKernel.cs and Colormaps.cs.
// Keep the two in sync. Packed parameter layout: KernelParams.ToArray().
//
// Custom palettes: a colormap index of 1000 or more (Colormaps.CustomBase) is a table of 256 colours
// (PaletteLut). C# sends each table one time (YAFE_Workers_SetPalette); a changed palette is a new table with
// a new index. A worker gets the table with the first band that needs it and keeps it for the next bands.

var YAFEFractalWorkersLib = {

    $YAFEW: {
        available: -1,
        pool: null,
        jobs: {},
        nextJob: 1,
        activity: 0,    // band results returned by the pool, any job (watchdog signal for C#)
        order: [],      // ids of jobs in start order; several jobs can run at once (Mandelbrot + Julia)
        blobUrl: null,  // revoked once every worker has loaded (ready) or failed
        settled: 0,
        created: 0,
        palettes: {},       // custom palette tables by colormap index: Uint8Array of 256 RGBA colours
        paletteOrder: [],   // their indices, oldest first

        // Runs inside each Web Worker (stringified into a Blob). It must stay self-contained.
        workerMain: function () {
            var RX = 0.0, RY = 0.0, SX = 0.0, SY = 0.0;
            var KIND = 0, ITER = 0, MU = 0.0;
            var LUT = null, LUT_INDEX = -1;   // the custom palette table this worker holds, and its colormap index

            function powGeneric(x, y, n) {
                var ax = 1.0, ay = 0.0, bx = x, by = y, t;
                while (n > 0) {
                    if ((n & 1) !== 0) {
                        t = ax * bx - ay * by;
                        ay = ax * by + ay * bx;
                        ax = t;
                    }
                    n >>= 1;
                    if (n > 0) {
                        t = bx * bx - by * by;
                        by = 2.0 * bx * by;
                        bx = t;
                    }
                }
                RX = ax; RY = ay;
            }

            function powInt(x, y, n) {
                if (n === 2) {
                    RX = x * x - y * y;
                    RY = 2.0 * x * y;
                    return;
                }
                powGeneric(x, y, n);
            }

            function step(family, d, x, y, cx, cy) {
                if (family === 1) {
                    powInt(Math.abs(x), Math.abs(y), d);
                } else if (family === 2) {
                    powInt(x, -y, d);
                } else if (family === 3) {
                    powInt(x, y, d);
                    RX = Math.abs(RX);
                } else {
                    powInt(x, y, d);
                }
                SX = RX + cx;
                SY = RY + cy;
            }

            function smoothCount(i, r2, degree) {
                if (degree < 2 || r2 <= 1.0) return i;
                var logZ = 0.5 * Math.log(r2);
                var mu = i + 1.0 - Math.log(logZ) / Math.log(degree);
                return mu < 0.0 ? 0.0 : mu;
            }

            function escapeTime(P, px, py) {
                var zx, zy, cx, cy;
                if (P.julia) { zx = px; zy = py; cx = P.cRe; cy = P.cIm; }
                else { zx = 0.0; zy = 0.0; cx = px; cy = py; }
                var radius = P.smooth ? Math.max(P.threshold, 256.0) : P.threshold;
                var bail2 = radius * radius;
                var maxIters = P.maxIters;
                var i = 0;
                if (P.family === 0 && P.degree === 2) {
                    var x2 = zx * zx, y2 = zy * zy;
                    while (x2 + y2 < bail2 && i < maxIters) {
                        zy = 2.0 * zx * zy + cy;
                        zx = x2 - y2 + cx;
                        x2 = zx * zx;
                        y2 = zy * zy;
                        i++;
                    }
                } else {
                    var family = P.family, degree = P.degree;
                    while (zx * zx + zy * zy < bail2 && i < maxIters) {
                        step(family, degree, zx, zy, cx, cy);
                        zx = SX; zy = SY;
                        i++;
                    }
                }
                ITER = i;
                if (i >= maxIters) { KIND = 1; MU = i; }
                else { KIND = 0; MU = P.smooth ? smoothCount(i, zx * zx + zy * zy, P.degree) : i; }
            }

            function henriksenMandelbrot(P, cx, cy) {
                var zx = 0.0, zy = 0.0, dzx = 1.0, dzy = 0.0;
                var tol = P.viewWidth / P.detail, tol2 = tol * tol;
                var bail2 = 500.0 * 500.0;
                var d = P.degree, i = 0, tx, ty, z2;
                while (i < P.maxIters) {
                    powInt(zx, zy, d - 1);
                    tx = d * (RX * dzx - RY * dzy) + 1.0;
                    ty = d * (RX * dzy + RY * dzx);
                    dzx = tx; dzy = ty;
                    step(0, d, zx, zy, cx, cy);
                    zx = SX; zy = SY;
                    z2 = zx * zx + zy * zy;
                    if (z2 > bail2) {
                        KIND = 0; ITER = i; MU = P.smooth ? smoothCount(i, z2, d) : i;
                        return;
                    }
                    if (z2 < tol2 * (dzx * dzx + dzy * dzy)) {
                        KIND = 2; ITER = i; MU = i;
                        return;
                    }
                    i++;
                }
                KIND = 3; ITER = i; MU = i;
            }

            function henriksenJulia(P, wx, wy) {
                var zx = wx, zy = wy, dzx = 1.0, dzy = 0.0;
                var cx = P.cRe, cy = P.cIm;
                var tol = P.viewWidth / P.detail;
                var bail2 = 500.0 * 500.0;
                var d = P.degree, i = 0, orbit = false, tx, ty, z2, ddx, ddy, den, nx, ny, ex, ey;
                while (i < P.maxIters) {
                    powInt(zx, zy, d - 1);
                    tx = d * (RX * dzx - RY * dzy);
                    ty = d * (RX * dzy + RY * dzx);
                    dzx = tx; dzy = ty;
                    step(0, d, zx, zy, cx, cy);
                    zx = SX; zy = SY;
                    z2 = zx * zx + zy * zy;
                    if (z2 > bail2) {
                        KIND = 0; ITER = i; MU = P.smooth ? smoothCount(i, z2, d) : i;
                        return;
                    }
                    ddx = dzx - 1.0; ddy = dzy;
                    den = ddx * ddx + ddy * ddy;
                    if (Math.sqrt(den) > 1e-12) {
                        nx = wx - zx; ny = wy - zy;
                        ex = (nx * ddx + ny * ddy) / den;
                        ey = (ny * ddx - nx * ddy) / den;
                        if (Math.abs(ex) < tol && Math.abs(ey) < tol) {
                            orbit = true;
                            break;
                        }
                    }
                    i++;
                }
                ITER = i; MU = i;
                KIND = (orbit && i > 5) ? 2 : 3;
            }

            function evaluate(P, x, y) {
                if (P.algorithm === 1 && P.family === 0) {
                    if (P.julia) henriksenJulia(P, x, y); else henriksenMandelbrot(P, x, y);
                } else {
                    escapeTime(P, x, y);
                }
            }

            // ---- colormaps (port of Colormaps.cs)
            function toByte(v) {
                if (!(v > 0.0)) return 0;
                if (v >= 1.0) return 255;
                return Math.floor(v * 255.0 + 0.5);
            }

            var GRADIENT = (function () {
                var t = new Uint8Array(256 * 3);
                for (var k = 0; k < 255; k++) {
                    var h6 = (k / 256.0) * 6.0, sector = Math.floor(h6), f = h6 - sector, q = 1.0 - f, r, g, b;
                    switch (((sector % 6) + 6) % 6) {
                        case 0: r = 1; g = f; b = 0; break;
                        case 1: r = q; g = 1; b = 0; break;
                        case 2: r = 0; g = 1; b = f; break;
                        case 3: r = 0; g = q; b = 1; break;
                        case 4: r = f; g = 0; b = 1; break;
                        default: r = 1; g = 0; b = q; break;
                    }
                    t[3 * k] = toByte(r); t[3 * k + 1] = toByte(g); t[3 * k + 2] = toByte(b);
                }
                return t; // entry 255 stays black
            })();

            var ULTRA = [0.0, 0, 7, 100, 0.16, 32, 107, 203, 0.42, 237, 255, 255, 0.6425, 255, 170, 0, 0.8575, 0, 2, 0, 1.0, 0, 7, 100];
            var FIRE = [0.0, 0, 0, 0, 0.35, 170, 20, 0, 0.6, 255, 120, 0, 0.85, 255, 230, 60, 1.0, 255, 255, 255];
            var OCEAN = [0.0, 0, 15, 50, 0.3, 0, 90, 170, 0.6, 60, 200, 220, 0.8, 230, 250, 255, 1.0, 0, 15, 50];

            function frac(v) { return v - Math.floor(v); }

            function put(out, o, r, g, b) {
                out[o] = r; out[o + 1] = g; out[o + 2] = b; out[o + 3] = 255;
            }

            function stops(s, t, out, o) {
                if (!(t > 0.0)) t = 0.0;
                if (t > 1.0) t = 1.0;
                var n = s.length / 4;
                for (var k = 0; k < n - 1; k++) {
                    var p0 = s[4 * k], p1 = s[4 * (k + 1)];
                    if (t <= p1 || k === n - 2) {
                        var f = p1 > p0 ? (t - p0) / (p1 - p0) : 0.0;
                        var r = s[4 * k + 1] + (s[4 * k + 5] - s[4 * k + 1]) * f;
                        var g = s[4 * k + 2] + (s[4 * k + 6] - s[4 * k + 2]) * f;
                        var b = s[4 * k + 3] + (s[4 * k + 7] - s[4 * k + 3]) * f;
                        put(out, o, toByte(r / 255.0), toByte(g / 255.0), toByte(b / 255.0));
                        return;
                    }
                }
                put(out, o, 0, 0, 0);
            }

            function shadeEscaped(cm, iter, mu, maxIters, out, o) {
                var i = iter;
                switch (cm) {
                    case 1:
                        put(out, o, toByte(Math.cos(i / 4.0) / 4.0 + 0.75), toByte(Math.cos(i / 5.0) / 4.0 + 0.75), toByte(Math.cos(i / 7.0) / 4.0 + 0.75));
                        return;
                    case 2:
                        put(out, o, toByte(Math.tan(i / 4.0) / 4.0 + 0.75), toByte(Math.tan(i / 5.0) / 4.0 + 0.75), toByte(Math.tan(i / 7.0) / 4.0 + 0.75));
                        return;
                    case 3: {
                        var idx = Math.floor(255.0 * i / maxIters);
                        if (idx < 0) idx = 0;
                        if (idx > 255) idx = 255;
                        put(out, o, GRADIENT[3 * idx], GRADIENT[3 * idx + 1], GRADIENT[3 * idx + 2]);
                        return;
                    }
                    case 4:
                        put(out, o, 255, 255, 255);
                        return;
                    case 5:
                        stops(ULTRA, frac(mu * 0.025), out, o);
                        return;
                    case 6:
                        stops(FIRE, 1.0 - Math.exp(-mu / 20.0), out, o);
                        return;
                    case 7:
                        stops(OCEAN, frac(mu * 0.03), out, o);
                        return;
                    case 8: {
                        var gv = toByte(1.0 - Math.exp(-mu / 30.0));
                        put(out, o, gv, gv, gv);
                        return;
                    }
                    default:
                        put(out, o, toByte(Math.sin(i / 4.0) / 4.0 + 0.75), toByte(Math.sin(i / 5.0) / 4.0 + 0.75), toByte(Math.sin(i / 7.0) / 4.0 + 0.75));
                        return;
                }
            }

            // Custom palette (port of PaletteLut.Shade): lut holds the 256 colours of one cycle as RGBA bytes.
            // Entry k is the colour at the phase (k + 0.5) / 256; the colour between two entries is interpolated
            // and entry 255 continues with entry 0. 0.03 is Colormaps.CustomDensity. count is the continuous count
            // of the iterations before the escape (port of FractalKernel.PaletteCount, see lutShift in unpack).
            function shadeLut(lut, count, out, o) {
                var t = count * 0.03;
                t -= Math.floor(t);
                if (!(t >= 0.0) || t >= 1.0) t = 0.0;
                var x = t * 256.0 - 0.5;
                var fl = Math.floor(x);
                var f = x - fl;
                var i0 = (fl & 255) << 2;
                var i1 = ((fl + 1) & 255) << 2;
                out[o] = Math.floor(lut[i0] + (lut[i1] - lut[i0]) * f + 0.5);
                out[o + 1] = Math.floor(lut[i0 + 1] + (lut[i1 + 1] - lut[i0 + 1]) * f + 0.5);
                out[o + 2] = Math.floor(lut[i0 + 2] + (lut[i1 + 2] - lut[i0 + 2]) * f + 0.5);
                out[o + 3] = 255;
            }

            function unpack(a) {
                return {
                    width: a[0] | 0, height: a[1] | 0, xmin: a[2], ymin: a[3], viewWidth: a[4], viewHeight: a[5],
                    panX: a[6], panY: a[7], maxIters: a[8] | 0, threshold: a[9], degree: a[10] | 0, detail: a[11] | 0,
                    family: a[12] | 0, algorithm: a[13] | 0, julia: a[14] !== 0, cRe: a[15], cIm: a[16],
                    colormap: a[17] | 0, smooth: a[18] !== 0, lut: null,
                    // The escape-time loop counts the iteration that leaves the radius, the Henriksen loops do not.
                    lutShift: ((a[13] | 0) === 1 && (a[12] | 0) === 0) ? 0.0 : 1.0
                };
            }

            function renderRows(P, row0, row1, out) {
                var o = 0;
                for (var row = row0; row < row1; row++) {
                    var y = P.ymin + (row / P.height) * P.viewHeight + P.panY;
                    for (var px = 0; px < P.width; px++) {
                        var x = P.xmin + (px / P.width) * P.viewWidth + P.panX;
                        evaluate(P, x, y);
                        if (KIND === 0) {
                            if (P.lut !== null) shadeLut(P.lut, MU - P.lutShift, out, o);
                            else shadeEscaped(P.colormap, ITER, MU, P.maxIters, out, o);
                        }
                        else if (KIND === 3) put(out, o, 184, 28, 74);
                        else put(out, o, 0, 0, 0);
                        o += 4;
                    }
                }
            }

            // Progressive pass (port of FractalKernel.RenderPassRow): evaluates the pixels (i * step, j * step)
            // of the sample rows j in [row0, row1) that the pass with step prev did not evaluate (prev 0 = no
            // earlier pass). Returns their colours in that order, 4 bytes each; the main thread paints the blocks.
            // The pixel coordinate uses the same expression as renderRows, so the colour is the same.
            function renderPass(P, step, prev, row0, row1) {
                var cols = Math.ceil(P.width / step);
                var oldCols = prev !== 0 ? Math.ceil(P.width / prev) : 0;
                var n = 0, j;
                for (j = row0; j < row1; j++) {
                    n += (prev !== 0 && (j * step) % prev === 0) ? cols - oldCols : cols;
                }
                var out = new Uint8Array(n * 4);
                var o = 0;
                for (j = row0; j < row1; j++) {
                    var py = j * step;
                    var y = P.ymin + (py / P.height) * P.viewHeight + P.panY;
                    var old = prev !== 0 && py % prev === 0;
                    for (var i = 0; i < cols; i++) {
                        var px = i * step;
                        if (old && px % prev === 0) continue;
                        var x = P.xmin + (px / P.width) * P.viewWidth + P.panX;
                        evaluate(P, x, y);
                        if (KIND === 0) {
                            if (P.lut !== null) shadeLut(P.lut, MU - P.lutShift, out, o);
                            else shadeEscaped(P.colormap, ITER, MU, P.maxIters, out, o);
                        }
                        else if (KIND === 3) put(out, o, 184, 28, 74);
                        else put(out, o, 0, 0, 0);
                        o += 4;
                    }
                }
                return out;
            }

            // Message: { job, pass, step, prev, row0, row1, p, custom, lut }. Without step (or step 1 and no
            // earlier pass) the rows are full image rows, returned complete. custom: the job uses a custom palette
            // table; lut: that table, sent when this worker does not hold it yet.
            self.onmessage = function (e) {
                var m = e.data;
                var pass = m.pass | 0;
                try {
                    var P = unpack(m.p);
                    if (m.lut) { LUT = m.lut; LUT_INDEX = P.colormap; }
                    if (m.custom) {
                        if (LUT === null || LUT_INDEX !== P.colormap) throw new Error('palette table ' + P.colormap + ' is not in the worker');
                        P.lut = LUT;
                    }
                    var step = m.step | 0, prev = m.prev | 0;
                    var out;
                    if (step <= 1 && prev === 0) {
                        out = new Uint8Array(P.width * (m.row1 - m.row0) * 4);
                        renderRows(P, m.row0, m.row1, out);
                    } else {
                        out = renderPass(P, step, prev, m.row0, m.row1);
                    }
                    self.postMessage({ job: m.job, pass: pass, row0: m.row0, row1: m.row1, buf: out.buffer }, [out.buffer]);
                } catch (err) {
                    self.postMessage({ job: m.job, pass: pass, row0: m.row0, row1: m.row1, error: String(err) });
                }
            };
            self.postMessage({ yafeReady: true });
        },

        init: function () {
            if (YAFEW.available >= 0) return YAFEW.available === 1;
            try {
                if (typeof Worker === 'undefined' || typeof Blob === 'undefined' || typeof URL === 'undefined' || !URL.createObjectURL) {
                    throw new Error('Worker, Blob or URL.createObjectURL is missing');
                }
                var src = '(' + YAFEW.workerMain.toString() + ')();';
                YAFEW.blobUrl = URL.createObjectURL(new Blob([src], { type: 'application/javascript' }));
                var hc = (typeof navigator !== 'undefined' && navigator.hardwareConcurrency) ? navigator.hardwareConcurrency : 4;
                var n = Math.max(1, Math.min(hc | 0, 16));
                YAFEW.pool = [];
                YAFEW.settled = 0;
                YAFEW.created = n;
                for (var k = 0; k < n; k++) {
                    var w = new Worker(YAFEW.blobUrl);
                    w.yafeBusy = false;
                    w.yafeReady = false;
                    w.onmessage = (function (wk) { return function (e) { YAFEW.onMessage(wk, e.data); }; })(w);
                    w.onerror = (function (wk) {
                        return function (e) {
                            if (e && e.preventDefault) e.preventDefault();
                            YAFEW.killWorker(wk, e && e.message ? e.message : String(e));
                        };
                    })(w);
                    YAFEW.pool.push(w);
                }
                YAFEW.available = 1;
                console.log('[YAFE] Created ' + n + ' Web Workers from a Blob URL (navigator.hardwareConcurrency=' + hc + ').');
            } catch (err) {
                YAFEW.available = 0;
                YAFEW.pool = null;
                YAFEW.revokeBlob();
                console.warn('[YAFE] Web Workers unavailable; CPU renders stay single-threaded: ' + err);
            }
            return YAFEW.available === 1;
        },

        revokeBlob: function () {
            if (YAFEW.blobUrl) {
                try { URL.revokeObjectURL(YAFEW.blobUrl); } catch (err) { }
                YAFEW.blobUrl = null;
            }
        },

        // A worker loaded (ready) or died: once all have settled the Blob URL is no longer needed.
        settle: function () {
            YAFEW.settled++;
            if (YAFEW.settled >= YAFEW.created) YAFEW.revokeBlob();
        },

        // A worker failed (script did not load, CSP worker-src, uncaught error): remove it from the pool.
        // The job it was serving fails (C# falls back to the single-thread path). When no worker is left,
        // Workers count as unavailable and every running job fails.
        killWorker: function (wk, message) {
            if (wk.yafeDead) return;
            wk.yafeDead = true;
            console.error('[YAFE] Web Worker error: ' + message);
            if (!wk.yafeReady) YAFEW.settle();
            try { wk.terminate(); } catch (err) { }
            if (YAFEW.pool) {
                var idx = YAFEW.pool.indexOf(wk);
                if (idx >= 0) YAFEW.pool.splice(idx, 1);
            }
            if (wk.yafeBusy) {
                var job = YAFEW.jobs[wk.yafeJob];
                if (job && job.state === 1) job.state = 4;
                wk.yafeBusy = false;
            }
            if (!YAFEW.pool || YAFEW.pool.length === 0) {
                YAFEW.available = 0;
                YAFEW.pool = null;
                for (var id in YAFEW.jobs) {
                    if (YAFEW.jobs[id].state === 1) YAFEW.jobs[id].state = 4;
                }
                console.warn('[YAFE] No Web Worker left; CPU renders fall back to a single thread.');
            }
        },

        // True when the steps are whole numbers, each one divides the step before it, and the last one is 1.
        validSteps: function (steps) {
            if (!steps.length || steps[steps.length - 1] !== 1) return false;
            for (var k = 0; k < steps.length; k++) {
                if (!(steps[k] >= 1) || steps[k] !== Math.floor(steps[k])) return false;
                if (k > 0 && (steps[k] >= steps[k - 1] || steps[k - 1] % steps[k] !== 0)) return false;
            }
            return true;
        },

        // One entry per pass: its sample rows (pixel row = row * step) and how many go into one band.
        // The last pass keeps the band size of the one-pass render. A coarse pass is a small share of the
        // work, so it gets fewer bands (fewer messages), still several per worker to balance uneven rows.
        makePasses: function (steps, height, workers) {
            var passes = [];
            for (var k = 0; k < steps.length; k++) {
                var step = steps[k];
                var rows = Math.ceil(height / step);
                var perBand = step === 1 ? Math.max(1, Math.min(16, Math.ceil(rows / (workers * 6))))
                                         : Math.max(1, Math.ceil(rows / (workers * 3)));
                passes.push({ index: k, step: step, prev: k > 0 ? steps[k - 1] : 0, rows: rows, perBand: perBand, nextRow: 0, rowsDone: 0 });
            }
            return passes;
        },

        // Writes the colours a worker returned for the sample rows [row0, row1) of a pass into the image, each
        // one as a block of step x step pixels centred on its pixel; the first block starts at the image edge
        // and the last one ends there (port of ProgressivePlan.BlockStart / BlockEnd). Blocks of one pass do
        // not overlap, and the block of a sample never holds the pixel of a sample of an earlier pass.
        //
        // Results do not arrive in pass order: a slow band of a coarse pass can come back after bands of a
        // finer pass for the same rows. job.level keeps, for every pixel, the pass that painted it (pass
        // index + 1, 0 = none), and a block is written only over pixels of an earlier (coarser) pass. So the
        // image never gets coarser again, and every pixel ends with its own colour in any arrival order.
        // Returns the number of samples.
        paint: function (job, ps, row0, row1, buf) {
            var W = job.width, H = job.height, step = ps.step, prev = ps.prev;
            if (step === 1 && prev === 0) {
                job.out.set(new Uint8Array(buf), row0 * W * 4);
                return (row1 - row0) * W;
            }
            var src = new Uint32Array(buf), out = job.out32, level = job.level, mark = ps.index + 1;
            var cols = Math.ceil(W / step), half = step >> 1, k = 0;
            for (var j = row0; j < row1; j++) {
                var py = j * step;
                var old = prev !== 0 && py % prev === 0;
                var y0 = j === 0 ? 0 : py - half;
                var y1 = j === ps.rows - 1 ? H : py - half + step;
                for (var i = 0; i < cols; i++) {
                    var px = i * step;
                    if (old && px % prev === 0) continue;
                    var c = src[k++];
                    if (step === 1) {
                        // The pixel of the sample itself.
                        out[py * W + px] = c;
                        level[py * W + px] = mark;
                        continue;
                    }
                    var x0 = i === 0 ? 0 : px - half;
                    var x1 = i === cols - 1 ? W : px - half + step;
                    for (var yy = y0; yy < y1; yy++) {
                        var o = yy * W;
                        for (var xx = x0; xx < x1; xx++) {
                            if (level[o + xx] < mark) {
                                out[o + xx] = c;
                                level[o + xx] = mark;
                            }
                        }
                    }
                }
            }
            return k;
        },

        // Gives the worker the next band. Among the running jobs with bands left, the job in the earliest
        // pass goes first (the oldest job on a tie): every view gets its coarse image before any view starts
        // a finer pass. Bands of one job go out in pass order; no pass waits for the pass before it, so
        // the results can arrive in any order (see paint).
        dispatch: function (w) {
            if (w.yafeDead) return;   // a dead worker never takes another band
            var job = null;
            var keep = [];
            for (var k = 0; k < YAFEW.order.length; k++) {
                var j = YAFEW.jobs[YAFEW.order[k]];
                if (!j || j.state !== 1) continue;   // copied, cancelled or failed: drop from the queue
                keep.push(j.id);
                if (j.pass < j.passes.length && (job === null || j.pass < job.pass)) job = j;
            }
            YAFEW.order = keep;
            if (job === null) {
                w.yafeBusy = false;
                return;
            }
            var index = job.pass;
            var ps = job.passes[index];
            var r0 = ps.nextRow;
            var r1 = Math.min(r0 + ps.perBand, ps.rows);
            ps.nextRow = r1;
            if (r1 >= ps.rows) job.pass++;
            job.bands++;
            w.yafeBusy = true;
            w.yafeJob = job.id;
            var msg = { job: job.id, pass: index, step: ps.step, prev: ps.prev, row0: r0, row1: r1, p: job.p };
            if (job.lut) {
                // Custom palette: the worker gets the table one time and keeps it until it gets another one.
                msg.custom = 1;
                if (w.yafeLut !== job.lutIndex) {
                    msg.lut = job.lut;
                    w.yafeLut = job.lutIndex;
                }
            }
            w.postMessage(msg);
        },

        onMessage: function (w, m) {
            if (w.yafeDead) return;   // late message from a terminated worker
            if (m && m.yafeReady) {
                if (!w.yafeReady) {
                    w.yafeReady = true;
                    YAFEW.settle();
                }
                return;
            }
            // Pool activity: every band result counts, for any job (also discarded ones). C# watches this
            // counter, not the progress of its own job, because free workers serve the oldest job first.
            YAFEW.activity++;
            var job = YAFEW.jobs[m.job];
            if (job && job.state === 1) {
                if (m.error) {
                    job.state = 4;
                    console.error('[YAFE] Web Worker job #' + m.job + ' failed: ' + m.error);
                } else {
                    var ps = job.passes[m.pass | 0];
                    job.pixelsDone += YAFEW.paint(job, ps, m.row0, m.row1, m.buf);
                    ps.rowsDone += m.row1 - m.row0;
                    while (job.passesDone < job.passes.length &&
                           job.passes[job.passesDone].rowsDone >= job.passes[job.passesDone].rows) {
                        job.passesDone++;
                    }
                    job.version++;
                    if (job.passesDone > 0 && job.tFirst === 0) job.tFirst = performance.now();
                    if (job.passesDone >= job.passes.length) {
                        job.state = 2;
                        job.t1 = performance.now();
                        console.log('[YAFE] Web Worker job #' + job.id + ' ' + job.width + 'x' + job.height +
                            ' done in ' + (job.t1 - job.t0).toFixed(1) + ' ms (' + YAFEW.pool.length +
                            ' workers, ' + job.bands + ' bands, passes ' + job.steps.join('/') +
                            ', first pass after ' + (job.tFirst - job.t0).toFixed(1) + ' ms).');
                    }
                }
            }
            // Results of cancelled jobs are discarded (job-id discard); the worker takes the next band.
            YAFEW.dispatch(w);
        }
    },

    // 1 while at least one worker is alive; drops to 0 when every worker failed.
    YAFE_Workers_Available: function () {
        return YAFEW.init() ? 1 : 0;
    },

    // Number of band results the pool has returned so far (any job). Changes while any worker makes progress.
    YAFE_Workers_Activity: function () {
        return YAFEW.activity;
    },

    YAFE_Workers_Count: function () {
        return (YAFEW.init() && YAFEW.pool) ? YAFEW.pool.length : 0;
    },

    // stepsPtr / stepCount: the pass block sizes (int32), for example 8, 4, 2, 1. Missing or invalid steps
    // give one full-resolution pass.
    YAFE_Workers_Start: function (packedPtr, length, stepsPtr, stepCount) {
        if (!YAFEW.init() || !YAFEW.pool || YAFEW.pool.length === 0) return 0;
        var p = [];
        for (var k = 0; k < length; k++) p.push(HEAPF64[(packedPtr >> 3) + k]);
        var steps = [];
        if (stepsPtr && stepCount > 0) {
            for (var s = 0; s < stepCount; s++) steps.push(HEAP32[(stepsPtr >> 2) + s]);
        }
        if (!YAFEW.validSteps(steps)) steps = [1];
        var width = p[0] | 0, height = p[1] | 0;
        var n = YAFEW.pool.length;
        // Custom palette (colormap index 1000 or more): the table C# sent for that index. Without a table the
        // workers use the default map, as the C# kernel does for an unknown index.
        var colormap = p[17] | 0;
        var lut = colormap >= 1000 ? (YAFEW.palettes[colormap] || null) : null;
        var job = {
            id: YAFEW.nextJob++, p: p, width: width, height: height, steps: steps, lut: lut, lutIndex: colormap,
            passes: YAFEW.makePasses(steps, height, n),
            pass: 0,          // index of the first pass that still has bands to hand out
            passesDone: 0,    // passes whose results are all painted; from 1 on the image is complete
            pixelsDone: 0, pixels: width * height, version: 0, bands: 0,
            out: new Uint8Array(width * height * 4), out32: null, level: null,
            state: 1, t0: performance.now(), t1: 0, tFirst: 0
        };
        job.out32 = new Uint32Array(job.out.buffer);
        if (steps.length > 1) job.level = new Uint8Array(width * height);   // see paint
        YAFEW.jobs[job.id] = job;
        YAFEW.order.push(job.id);
        for (var w = 0; w < n; w++) {
            if (!YAFEW.pool[w].yafeBusy) YAFEW.dispatch(YAFEW.pool[w]);
        }
        return job.id;
    },

    // Fraction of the pixels evaluated so far (every pixel is evaluated one time).
    YAFE_Workers_Progress: function (jobId) {
        var job = YAFEW.jobs[jobId];
        if (!job) return -1;
        return job.pixelsDone / job.pixels;
    },

    // Passes that are complete. From 1 on, the job has a complete (coarse) image.
    YAFE_Workers_PassesDone: function (jobId) {
        var job = YAFEW.jobs[jobId];
        return job ? job.passesDone : 0;
    },

    // Changes every time a band result changes the image of the job.
    YAFE_Workers_ImageVersion: function (jobId) {
        var job = YAFEW.jobs[jobId];
        return job ? job.version : 0;
    },

    // Copies the current image of a job that has its first pass complete; the job goes on.
    // Returns the block size of the last complete pass, or 0 when nothing was copied.
    YAFE_Workers_CopyImage: function (jobId, dstPtr, length) {
        var job = YAFEW.jobs[jobId];
        if (!job || job.passesDone < 1 || length < job.out.length) return 0;
        HEAPU8.set(job.out, dstPtr);
        return job.passes[job.passesDone - 1].step;
    },

    // 0 unknown, 1 running, 2 done, 3 cancelled, 4 failed
    YAFE_Workers_State: function (jobId) {
        var job = YAFEW.jobs[jobId];
        return job ? job.state : 0;
    },

    YAFE_Workers_ElapsedMs: function (jobId) {
        var job = YAFEW.jobs[jobId];
        if (!job) return -1;
        return (job.t1 > 0 ? job.t1 : performance.now()) - job.t0;
    },

    YAFE_Workers_CopyResult: function (jobId, dstPtr, length) {
        var job = YAFEW.jobs[jobId];
        if (!job || job.state !== 2 || length < job.out.length) return 0;
        HEAPU8.set(job.out, dstPtr);
        delete YAFEW.jobs[jobId];
        return 1;
    },

    YAFE_Workers_Cancel: function (jobId) {
        var job = YAFEW.jobs[jobId];
        if (job) {
            job.state = 3;
            delete YAFEW.jobs[jobId];
        }
    },

    // 1 when the table of the custom palette with this colormap index is here.
    YAFE_Workers_HasPalette: function (index) {
        return YAFEW.palettes[index] ? 1 : 0;
    },

    // Keeps a copy of a custom palette table (256 RGBA colours) for the jobs that start with this colormap index.
    // Only the newest tables are kept; a job holds its own reference, so an old table lives as long as its jobs.
    YAFE_Workers_SetPalette: function (index, ptr, length) {
        if (length < 1024) return;
        if (!YAFEW.palettes[index]) YAFEW.paletteOrder.push(index);
        YAFEW.palettes[index] = new Uint8Array(HEAPU8.subarray(ptr, ptr + 1024));
        while (YAFEW.paletteOrder.length > 8) {
            delete YAFEW.palettes[YAFEW.paletteOrder.shift()];
        }
    },

    YAFE_GetQueryParam: function (namePtr) {
        var name = UTF8ToString(namePtr);
        var value = null;
        try {
            value = new URLSearchParams(window.location.search).get(name);
        } catch (err) {
            value = null;
        }
        if (value === null) return 0;
        var size = lengthBytesUTF8(value) + 1;
        var buffer = _malloc(size);
        stringToUTF8(value, buffer, size);
        return buffer;
    }
};

autoAddDeps(YAFEFractalWorkersLib, '$YAFEW');
mergeInto(LibraryManager.library, YAFEFractalWorkersLib);
