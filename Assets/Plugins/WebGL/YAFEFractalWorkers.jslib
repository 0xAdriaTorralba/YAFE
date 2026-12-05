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
// The worker kernel below is a JS port of Assets/YAFE/Compute/FractalKernel.cs and Colormaps.cs.
// Keep the two in sync. Packed parameter layout: KernelParams.ToArray().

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

        // Runs inside each Web Worker (stringified into a Blob). It must stay self-contained.
        workerMain: function () {
            var RX = 0.0, RY = 0.0, SX = 0.0, SY = 0.0;
            var KIND = 0, ITER = 0, MU = 0.0;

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

            function unpack(a) {
                return {
                    width: a[0] | 0, height: a[1] | 0, xmin: a[2], ymin: a[3], viewWidth: a[4], viewHeight: a[5],
                    panX: a[6], panY: a[7], maxIters: a[8] | 0, threshold: a[9], degree: a[10] | 0, detail: a[11] | 0,
                    family: a[12] | 0, algorithm: a[13] | 0, julia: a[14] !== 0, cRe: a[15], cIm: a[16],
                    colormap: a[17] | 0, smooth: a[18] !== 0
                };
            }

            function renderRows(P, row0, row1, out) {
                var o = 0;
                for (var row = row0; row < row1; row++) {
                    var y = P.ymin + (row / P.height) * P.viewHeight + P.panY;
                    for (var px = 0; px < P.width; px++) {
                        var x = P.xmin + (px / P.width) * P.viewWidth + P.panX;
                        evaluate(P, x, y);
                        if (KIND === 0) shadeEscaped(P.colormap, ITER, MU, P.maxIters, out, o);
                        else if (KIND === 3) put(out, o, 184, 28, 74);
                        else put(out, o, 0, 0, 0);
                        o += 4;
                    }
                }
            }

            self.onmessage = function (e) {
                var m = e.data;
                try {
                    var P = unpack(m.p);
                    var out = new Uint8Array(P.width * (m.row1 - m.row0) * 4);
                    renderRows(P, m.row0, m.row1, out);
                    self.postMessage({ job: m.job, row0: m.row0, row1: m.row1, buf: out.buffer }, [out.buffer]);
                } catch (err) {
                    self.postMessage({ job: m.job, row0: m.row0, row1: m.row1, error: String(err) });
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

        // Gives the worker the next band of the oldest running job that still has rows to hand out.
        dispatch: function (w) {
            if (w.yafeDead) return;   // a dead worker never takes another band
            var job = null;
            var keep = [];
            for (var k = 0; k < YAFEW.order.length; k++) {
                var j = YAFEW.jobs[YAFEW.order[k]];
                if (!j || j.state !== 1) continue;   // copied, cancelled or failed: drop from the queue
                keep.push(j.id);
                if (job === null && j.nextRow < j.height) job = j;
            }
            YAFEW.order = keep;
            if (job === null) {
                w.yafeBusy = false;
                return;
            }
            var r0 = job.nextRow;
            var r1 = Math.min(r0 + job.rowsPerBand, job.height);
            job.nextRow = r1;
            w.yafeBusy = true;
            w.yafeJob = job.id;
            w.postMessage({ job: job.id, row0: r0, row1: r1, p: job.p });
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
                    job.out.set(new Uint8Array(m.buf), m.row0 * job.width * 4);
                    job.rowsDone += m.row1 - m.row0;
                    if (job.rowsDone >= job.height) {
                        job.state = 2;
                        job.t1 = performance.now();
                        console.log('[YAFE] Web Worker job #' + job.id + ' ' + job.width + 'x' + job.height +
                            ' done in ' + (job.t1 - job.t0).toFixed(1) + ' ms (' + YAFEW.pool.length +
                            ' workers, ' + job.bands + ' bands of ' + job.rowsPerBand + ' rows).');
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

    YAFE_Workers_Start: function (packedPtr, length) {
        if (!YAFEW.init() || !YAFEW.pool || YAFEW.pool.length === 0) return 0;
        var p = [];
        for (var k = 0; k < length; k++) p.push(HEAPF64[(packedPtr >> 3) + k]);
        var width = p[0] | 0, height = p[1] | 0;
        var n = YAFEW.pool.length;
        var rowsPerBand = Math.max(1, Math.min(16, Math.ceil(height / (n * 6))));
        var job = {
            id: YAFEW.nextJob++, p: p, width: width, height: height, rowsPerBand: rowsPerBand,
            bands: Math.ceil(height / rowsPerBand), nextRow: 0, rowsDone: 0,
            out: new Uint8Array(width * height * 4), state: 1, t0: performance.now(), t1: 0
        };
        YAFEW.jobs[job.id] = job;
        YAFEW.order.push(job.id);
        for (var w = 0; w < n; w++) {
            if (!YAFEW.pool[w].yafeBusy) YAFEW.dispatch(YAFEW.pool[w]);
        }
        return job.id;
    },

    YAFE_Workers_Progress: function (jobId) {
        var job = YAFEW.jobs[jobId];
        if (!job) return -1;
        return job.rowsDone / job.height;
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
