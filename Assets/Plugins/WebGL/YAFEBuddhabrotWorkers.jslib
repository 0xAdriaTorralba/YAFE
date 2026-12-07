// YAFE: Buddhabrot / Anti-Buddhabrot / Nebulabrot orbit accumulation for WebGL builds with Web Workers.
//
// Unity 2021.3 does not run managed (C#) threads on WebGL, so the C# side
// (Assets/YAFE/Compute/BuddhabrotWebWorkers.cs) starts a job here. The job hands batches of samples to its own
// pool of Web Workers (navigator.hardwareConcurrency - 1; one core stays with the page). A worker runs one batch
// into a histogram of the view and returns the histogram and the cell statistics as transferable ArrayBuffers;
// this file adds them to the totals of the job: even batches to half A, odd batches to half B (two independent
// estimates of the image; their difference is the noise). The buffers go back to a worker with its next batch,
// so a running job allocates nothing. C# copies the totals into its own arrays through HEAPF32 / HEAPF64
// (YAFE_Buddha_Collect), tone-maps them and sends importance tables back (YAFE_Buddha_SetTable).
// No SharedArrayBuffer is used, so no COOP/COEP headers are needed (GitHub Pages works). The workers are
// created from a Blob URL when the first orbit image starts, so the page loads no extra file and a page that
// never shows an orbit image starts no worker.
//
// The worker code below is a JS port of Assets/YAFE/Compute/BuddhabrotRandom.cs, BuddhabrotKernel.cs and
// BuddhabrotCellTable.Sample (same random numbers, same arithmetic, same counts). Keep them in sync.
// Packed parameter layout: BuddhabrotParams.ToArray().
// This pool is separate from YAFEFractalWorkers.jslib (escape-time renders), which this file does not touch.

var YAFEBuddhabrotWorkersLib = {

    $YAFEBB: {
        available: -1,
        pool: null,
        jobs: {},
        active: 0,       // id of the job the workers serve (one accumulation at a time)
        nextJob: 1,
        activity: 0,     // batch results returned by the pool, any job (watchdog signal for C#)
        blobUrl: null,   // revoked once every worker has loaded (ready) or failed
        settled: 0,
        created: 0,
        spare: [],       // histogram buffers of ended jobs, reused by the next job of the same size
        targetMs: 150,   // worker time of one batch once the job runs (cancel latency, merge cost)
        firstSamples: 256,
        minSamples: 64,
        maxSamples: 1048576,

        // Runs inside each Web Worker (stringified into a Blob). It must stay self-contained.
        workerMain: function () {
            // ---- random numbers (port of BuddhabrotRandom.cs): xoshiro128**, 32-bit words
            var S0 = 0, S1 = 0, S2 = 0, S3 = 0;

            function mix(h) {
                h = h >>> 0;
                h = (h ^ (h >>> 16)) >>> 0;
                h = Math.imul(h, 0x85EBCA6B) >>> 0;
                h = (h ^ (h >>> 13)) >>> 0;
                h = Math.imul(h, 0xC2B2AE35) >>> 0;
                h = (h ^ (h >>> 16)) >>> 0;
                return h;
            }

            function seedBatch(seed, batch) {
                var x = ((seed >>> 0) ^ mix((batch + 0x9E3779B9) >>> 0)) >>> 0;
                S0 = mix((x + 0x9E3779B9) >>> 0);
                S1 = mix((x + 0x3C6EF372) >>> 0);
                S2 = mix((x + 0xDAA66D2B) >>> 0);
                S3 = mix((x + 0x78DDE6E4) >>> 0);
                if ((S0 | S1 | S2 | S3) === 0) S0 = 1;
            }

            function rotl(x, k) {
                return ((x << k) | (x >>> (32 - k))) >>> 0;
            }

            function nextUInt() {
                var result = Math.imul(rotl(Math.imul(S1, 5) >>> 0, 7), 9) >>> 0;
                var t = (S1 << 9) >>> 0;
                S2 = (S2 ^ S0) >>> 0;
                S3 = (S3 ^ S1) >>> 0;
                S1 = (S1 ^ S2) >>> 0;
                S0 = (S0 ^ S3) >>> 0;
                S2 = (S2 ^ t) >>> 0;
                S3 = rotl(S3, 11);
                return result;
            }

            // 32 random bits times 2^-32: exact in double, the same value as in C#.
            function nextDouble() {
                return nextUInt() * 2.3283064365386963e-10;
            }

            // ---- maps (port of FractalKernel.Step / PowInt)
            var RX = 0.0, RY = 0.0, SX = 0.0, SY = 0.0;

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

            // ---- sampler (port of BuddhabrotKernel.cs)
            var ESC = 0;   // escape iteration of the last orbit (0 = did not escape)

            function inCardioidOrBulb(x, y) {
                var xm = x - 0.25;
                var y2 = y * y;
                var q = xm * xm + y2;
                if (q * (q + xm) <= 0.25 * y2) return true;
                var xp = x + 1.0;
                return xp * xp + y2 <= 0.0625;
            }

            function limit(P, c) {
                return c <= 0 ? P.limit0 : (c === 1 ? P.limit1 : P.limit2);
            }

            function channelsTaking(P, escaped, escapeIter) {
                if (P.mode === 2) return escaped ? 0 : 1;
                if (!escaped) return 0;
                var m = 0;
                while (m < P.channels && escapeIter <= limit(P, m)) m++;
                return m;
            }

            function orbit(P, cx, cy, ox, oy) {
                var maxIters = P.maxIters, bail2 = P.bail2;
                var x = 0.0, y = 0.0, n = 0;
                if (P.family === 0 && P.degree === 2) {
                    var x2 = 0.0, y2 = 0.0;
                    while (n < maxIters) {
                        y = 2.0 * x * y + cy;
                        x = x2 - y2 + cx;
                        x2 = x * x;
                        y2 = y * y;
                        n++;
                        if (x2 + y2 >= bail2) {
                            ESC = n;
                            return n - 1;
                        }
                        ox[n - 1] = x;
                        oy[n - 1] = y;
                    }
                } else {
                    var family = P.family, degree = P.degree;
                    while (n < maxIters) {
                        step(family, degree, x, y, cx, cy);
                        x = SX; y = SY;
                        n++;
                        if (x * x + y * y >= bail2) {
                            ESC = n;
                            return n - 1;
                        }
                        ox[n - 1] = x;
                        oy[n - 1] = y;
                    }
                }
                ESC = 0;
                return n;
            }

            // BuddhabrotKernel.FirstCountedPoint: index 0 holds z_1 = c, the sample point itself; counting starts at z_2.
            var FIRST = 1;

            function plot(P, ox, oy, first, count, channels, w, hist) {
                var width = P.width, height = P.height, stride = P.channels;
                var x0 = P.x0, y0 = P.y0, sx = P.scaleX, sy = P.scaleY, mirror = P.mirror;
                var hits = 0, k, c, o, fx, fy, gy, px;
                for (k = first; k < count; k++) {
                    fx = (ox[k] - x0) * sx;
                    if (!(fx >= 0.0 && fx < width)) continue;
                    px = fx | 0;
                    fy = (oy[k] - y0) * sy;
                    if (fy >= 0.0 && fy < height) {
                        o = ((fy | 0) * width + px) * stride;
                        for (c = 0; c < channels; c++) hist[o + c] += w;
                        hits++;
                    }
                    if (mirror) {
                        gy = (-oy[k] - y0) * sy;
                        if (gy >= 0.0 && gy < height) {
                            o = ((gy | 0) * width + px) * stride;
                            for (c = 0; c < channels; c++) hist[o + c] += w;
                            hits++;
                        }
                    }
                }
                return hits;
            }

            // Port of BuddhabrotCellTable.Sample: column from the integer part, coin from the fraction.
            function sampleCell(T) {
                var r = nextDouble() * T.cells;
                var i = r | 0;
                var coin = r - i;
                return coin < T.prob[i] ? i : T.alias[i];
            }

            // cs: work of the samples per cell (SampleCost 4 + iterations + counted points), ch: their points in the view.
            function runBatch(P, T, batch, samples, hist, ox, oy, cs, ch) {
                seedBatch(P.seed, batch);
                var cellsX = P.cellsX, cellsY = P.cellsY;
                var cellW = P.domainWidth / cellsX, cellH = P.domainHeight / cellsY;
                var total = 0, s, cx, cy, cell, w, u, v, hits, cost, count, channels;
                for (s = 0; s < samples; s++) {
                    if (T !== null) {
                        cell = sampleCell(T);
                        w = T.weight[cell];
                        u = nextDouble(); v = nextDouble();
                        cx = P.domainX + ((cell % cellsX) + u) * cellW;
                        cy = P.domainY + (((cell / cellsX) | 0) + v) * cellH;
                    } else {
                        w = 1.0;
                        u = nextDouble(); v = nextDouble();
                        cx = P.domainX + u * P.domainWidth;
                        cy = P.domainY + v * P.domainHeight;
                        cell = ((v * cellsY) | 0) * cellsX + ((u * cellsX) | 0);
                    }
                    hits = 0;
                    cost = 4;
                    if (!(P.skipCardioid && inCardioidOrBulb(cx, cy))) {
                        count = orbit(P, cx, cy, ox, oy);
                        cost += ESC > 0 ? ESC : P.maxIters;
                        channels = channelsTaking(P, ESC > 0, ESC);
                        if (channels > 0 && count > FIRST) {
                            hits = plot(P, ox, oy, FIRST, count, channels, w, hist);
                            cost += count - FIRST;
                        }
                    }
                    cs[cell] += cost;
                    ch[cell] += hits;
                    total += hits;
                }
                return total;
            }

            function unpack(a) {
                return {
                    width: a[0] | 0, height: a[1] | 0, x0: a[2], y0: a[3], scaleX: a[4], scaleY: a[5],
                    maxIters: a[6] | 0, bail2: a[7], degree: a[8] | 0, family: a[9] | 0, mode: a[10] | 0,
                    channels: a[11] | 0, limit0: a[12] | 0, limit1: a[13] | 0, limit2: a[14] | 0,
                    domainX: a[15], domainY: a[16], domainWidth: a[17], domainHeight: a[18],
                    mirror: a[19] !== 0, skipCardioid: a[20] !== 0, seed: a[21] >>> 0,
                    cellsX: a[22] | 0, cellsY: a[23] | 0
                };
            }

            var TABLE = null, TABLE_KEY = '';
            var OX = null, OY = null;

            // Recycled buffer of the right size (cleared), or a new one.
            function floats(buf, n) {
                if (buf && buf.byteLength === n * 4) { var a = new Float32Array(buf); a.fill(0); return a; }
                return new Float32Array(n);
            }

            function doubles(buf, n) {
                if (buf && buf.byteLength === n * 8) { var a = new Float64Array(buf); a.fill(0); return a; }
                return new Float64Array(n);
            }

            // Message: { job, batch, samples, p, tableKey, table?, hist?, cs?, ch? }. A table comes with the first
            // batch of its version; the worker keeps it. A batch whose table this worker does not have samples
            // uniformly (also unbiased; it does not happen with the bookkeeping of the main thread).
            self.onmessage = function (e) {
                var m = e.data;
                try {
                    var P = unpack(m.p);
                    if (m.table) {
                        TABLE = { cells: m.table.cells | 0, prob: m.table.prob, alias: m.table.alias, weight: m.table.weight };
                        TABLE_KEY = m.tableKey;
                    }
                    var T = (m.tableKey && m.tableKey === TABLE_KEY && TABLE !== null && TABLE.cells === P.cellsX * P.cellsY) ? TABLE : null;
                    var len = P.width * P.height * P.channels, cells = P.cellsX * P.cellsY;
                    var hist = floats(m.hist, len), cs = doubles(m.cs, cells), ch = doubles(m.ch, cells);
                    if (OX === null || OX.length < P.maxIters) {
                        OX = new Float64Array(P.maxIters);
                        OY = new Float64Array(P.maxIters);
                    }
                    var t0 = performance.now();
                    var hits = runBatch(P, T, m.batch >>> 0, m.samples | 0, hist, OX, OY, cs, ch);
                    var ms = performance.now() - t0;
                    self.postMessage({ job: m.job, batch: m.batch, samples: m.samples, hits: hits, ms: ms,
                                       hist: hist.buffer, cs: cs.buffer, ch: ch.buffer },
                                     [hist.buffer, cs.buffer, ch.buffer]);
                } catch (err) {
                    self.postMessage({ job: m.job, batch: m.batch, error: String(err) });
                }
            };
            self.postMessage({ yafeReady: true });
        },

        init: function () {
            if (YAFEBB.available >= 0) return YAFEBB.available === 1;
            try {
                if (typeof Worker === 'undefined' || typeof Blob === 'undefined' || typeof URL === 'undefined' || !URL.createObjectURL) {
                    throw new Error('Worker, Blob or URL.createObjectURL is missing');
                }
                var src = '(' + YAFEBB.workerMain.toString() + ')();';
                YAFEBB.blobUrl = URL.createObjectURL(new Blob([src], { type: 'application/javascript' }));
                var hc = (typeof navigator !== 'undefined' && navigator.hardwareConcurrency) ? navigator.hardwareConcurrency : 4;
                // One core stays with the page (Unity main thread, tone mapping, merging the histograms).
                var n = Math.max(1, Math.min((hc | 0) - 1, 15));
                YAFEBB.pool = [];
                YAFEBB.settled = 0;
                YAFEBB.created = n;
                for (var k = 0; k < n; k++) {
                    var w = new Worker(YAFEBB.blobUrl);
                    w.yafeBusy = false;
                    w.yafeReady = false;
                    w.yafeTableKey = '';
                    w.onmessage = (function (wk) { return function (e) { YAFEBB.onMessage(wk, e.data); }; })(w);
                    w.onerror = (function (wk) {
                        return function (e) {
                            if (e && e.preventDefault) e.preventDefault();
                            YAFEBB.killWorker(wk, e && e.message ? e.message : String(e));
                        };
                    })(w);
                    YAFEBB.pool.push(w);
                }
                YAFEBB.available = 1;
                console.log('[YAFE] Buddhabrot: created ' + n + ' Web Workers from a Blob URL (navigator.hardwareConcurrency=' + hc + ').');
            } catch (err) {
                YAFEBB.available = 0;
                YAFEBB.pool = null;
                YAFEBB.revokeBlob();
                console.warn('[YAFE] Buddhabrot: Web Workers unavailable; orbit images use the main thread: ' + err);
            }
            return YAFEBB.available === 1;
        },

        revokeBlob: function () {
            if (YAFEBB.blobUrl) {
                try { URL.revokeObjectURL(YAFEBB.blobUrl); } catch (err) { }
                YAFEBB.blobUrl = null;
            }
        },

        settle: function () {
            YAFEBB.settled++;
            if (YAFEBB.settled >= YAFEBB.created) YAFEBB.revokeBlob();
        },

        // A worker failed (script did not load, CSP worker-src, uncaught error): remove it from the pool. Its batch
        // is lost, which does not bias the image (the batch is not counted). When no worker is left, Workers count
        // as unavailable and every running job fails (C# goes on on the main thread).
        killWorker: function (wk, message) {
            if (wk.yafeDead) return;
            wk.yafeDead = true;
            console.error('[YAFE] Buddhabrot Web Worker error: ' + message);
            if (!wk.yafeReady) YAFEBB.settle();
            try { wk.terminate(); } catch (err) { }
            if (YAFEBB.pool) {
                var idx = YAFEBB.pool.indexOf(wk);
                if (idx >= 0) YAFEBB.pool.splice(idx, 1);
            }
            if (wk.yafeBusy) {
                var job = YAFEBB.jobs[wk.yafeJob];
                if (job) job.inflight--;
                wk.yafeBusy = false;
            }
            if (!YAFEBB.pool || YAFEBB.pool.length === 0) {
                YAFEBB.available = 0;
                YAFEBB.pool = null;
                for (var id in YAFEBB.jobs) {
                    if (YAFEBB.jobs[id].state === 1) YAFEBB.jobs[id].state = 4;
                }
                console.warn('[YAFE] Buddhabrot: no Web Worker left; orbit images use the main thread.');
            }
        },

        // Buffers for the next batch of the job: its own returned buffers, else the buffers of an ended job of the
        // same size, else none (the worker allocates them).
        takeBuffers: function (job) {
            if (job.free.length > 0) return job.free.pop();
            for (var k = YAFEBB.spare.length - 1; k >= 0; k--) {
                var s = YAFEBB.spare[k];
                if (s.hist.byteLength === job.len * 4 && s.cs.byteLength === job.cells * 8) {
                    YAFEBB.spare.splice(k, 1);
                    return s;
                }
            }
            return null;
        },

        keepSpare: function (m) {
            if (!m || !m.hist || !m.cs || !m.ch) return;
            // Only buffers that the running job can take (an export job of another size leaves none behind).
            var job = YAFEBB.jobs[YAFEBB.active];
            if (job && (m.hist.byteLength !== job.len * 4 || m.cs.byteLength !== job.cells * 8)) return;
            if (YAFEBB.spare.length >= 32) YAFEBB.spare.shift();
            YAFEBB.spare.push({ hist: m.hist, cs: m.cs, ch: m.ch });
        },

        // Gives the worker the next batch of the active job, or leaves it idle.
        dispatch: function (w) {
            if (w.yafeDead) return;
            var job = YAFEBB.jobs[YAFEBB.active];
            if (!job || job.state !== 1) {
                w.yafeBusy = false;
                return;
            }
            var msg = { job: job.id, batch: job.nextBatch++, samples: job.batchSamples, p: job.p, tableKey: job.tableKey };
            var transfer = [];
            var bufs = YAFEBB.takeBuffers(job);
            if (bufs) {
                msg.hist = bufs.hist; msg.cs = bufs.cs; msg.ch = bufs.ch;
                transfer = [bufs.hist, bufs.cs, bufs.ch];
            }
            if (job.tableKey && w.yafeTableKey !== job.tableKey) {
                msg.table = job.table;   // copied (structured clone); the worker keeps it
                w.yafeTableKey = job.tableKey;
            }
            w.yafeBusy = true;
            w.yafeJob = job.id;
            w.yafeBatchKey = job.tableKey;   // table of this batch (only batches of the current table size the next)
            job.inflight++;
            job.batches++;
            w.postMessage(msg, transfer);
        },

        merge: function (job, m, sameTable) {
            var h = new Float32Array(m.hist);
            var even = (m.batch & 1) === 0;
            var tot = even ? job.a : job.b;
            var n = tot.length, i;
            for (i = 0; i < n; i++) tot[i] += h[i];
            var cs = new Float64Array(m.cs), ch = new Float64Array(m.ch), cells = job.cells;
            for (i = 0; i < cells; i++) {
                job.cs[i] += cs[i];
                job.ch[i] += ch[i];
            }
            if (even) job.samplesA += m.samples; else job.samplesB += m.samples;
            job.hits += m.hits;
            job.results++;
            job.workerMs += m.ms;
            job.free.push({ hist: m.hist, cs: m.cs, ch: m.ch });
            // Next batch size: about targetMs of worker time, growing at most 4x per result so the first
            // images come quickly. A batch of an older table does not count: a new table can make a sample much
            // dearer (YAFE_Buddha_SetTable starts small again).
            if (sameTable) {
                var ideal = m.samples * YAFEBB.targetMs / Math.max(1.0, m.ms);
                var next = Math.min(ideal, job.batchSamples * 4);
                job.batchSamples = Math.max(YAFEBB.minSamples, Math.min(YAFEBB.maxSamples, Math.round(next)));
            }
        },

        onMessage: function (w, m) {
            if (w.yafeDead) return;   // late message from a terminated worker
            if (m && m.yafeReady) {
                if (!w.yafeReady) {
                    w.yafeReady = true;
                    YAFEBB.settle();
                }
                return;
            }
            YAFEBB.activity++;
            w.yafeBusy = false;
            var job = YAFEBB.jobs[m.job];
            if (job) job.inflight--;
            if (job && job.state === 1) {
                if (m.error) {
                    job.state = 4;
                    console.error('[YAFE] Buddhabrot Web Worker job #' + m.job + ' failed: ' + m.error);
                } else {
                    YAFEBB.merge(job, m, w.yafeBatchKey === job.tableKey);
                }
            } else if (!m.error) {
                // Result of a cancelled job: its counts are discarded, its buffers serve the next job.
                YAFEBB.keepSpare(m);
            }
            YAFEBB.dispatch(w);
        }
    },

    // 1 while at least one worker is alive (creates the pool on the first call); 0 when Workers are unavailable.
    YAFE_Buddha_Available: function () {
        return YAFEBB.init() ? 1 : 0;
    },

    YAFE_Buddha_Count: function () {
        return (YAFEBB.init() && YAFEBB.pool) ? YAFEBB.pool.length : 0;
    },

    // Batch results returned by the pool so far (any job). Changes while any worker makes progress.
    YAFE_Buddha_Activity: function () {
        return YAFEBB.activity;
    },

    // packedPtr / length: BuddhabrotParams.ToArray(). Starts the accumulation and returns the job id (0 = no
    // worker). The pool serves one accumulation at a time: an older job still running is cancelled.
    YAFE_Buddha_Start: function (packedPtr, length) {
        if (!YAFEBB.init() || !YAFEBB.pool || YAFEBB.pool.length === 0) return 0;
        if (length < 24) return 0;
        var p = [];
        for (var k = 0; k < length; k++) p.push(HEAPF64[(packedPtr >> 3) + k]);
        var width = p[0] | 0, height = p[1] | 0, channels = p[11] | 0, cells = (p[22] | 0) * (p[23] | 0);
        if (width <= 0 || height <= 0 || channels <= 0 || cells <= 0) return 0;
        for (var id in YAFEBB.jobs) {
            YAFEBB.jobs[id].state = 3;
            delete YAFEBB.jobs[id];
        }
        var len = width * height * channels;
        // Spare buffers of another size (an export) would only hold memory.
        YAFEBB.spare = YAFEBB.spare.filter(function (b) { return b.hist.byteLength === len * 4 && b.cs.byteLength === cells * 8; });
        var job = {
            id: YAFEBB.nextJob++, p: p, len: len, cells: cells,
            a: new Float32Array(len), b: new Float32Array(len),
            cs: new Float64Array(cells), ch: new Float64Array(cells),
            samplesA: 0, samplesB: 0, hits: 0, results: 0, batches: 0, workerMs: 0,
            nextBatch: 0, batchSamples: YAFEBB.firstSamples, free: [], inflight: 0,
            table: null, tableKey: '', state: 1, t0: performance.now()
        };
        YAFEBB.jobs[job.id] = job;
        YAFEBB.active = job.id;
        for (var w = 0; w < YAFEBB.pool.length; w++) {
            if (!YAFEBB.pool[w].yafeBusy) YAFEBB.dispatch(YAFEBB.pool[w]);
        }
        return job.id;
    },

    // 0 unknown (cancelled and released), 1 running, 4 failed
    YAFE_Buddha_State: function (jobId) {
        var job = YAFEBB.jobs[jobId];
        return job ? job.state : 0;
    },

    // Samples merged into the totals so far.
    YAFE_Buddha_Samples: function (jobId) {
        var job = YAFEBB.jobs[jobId];
        return job ? job.samplesA + job.samplesB : 0;
    },

    // Batch results merged into the totals so far (changes when Collect would give new counts).
    YAFE_Buddha_Results: function (jobId) {
        var job = YAFEBB.jobs[jobId];
        return job ? job.results : 0;
    },

    // Copies the totals of a running job: halves A and B (length floats each), the cell statistics (cells doubles
    // each) and four numbers (samples of A, samples of B, orbit points in the view, results). The job goes on.
    // Returns 1, or 0 when the job is unknown or the sizes differ (nothing is copied).
    YAFE_Buddha_Collect: function (jobId, aPtr, bPtr, length, csPtr, chPtr, cells, totalsPtr) {
        var job = YAFEBB.jobs[jobId];
        if (!job || length !== job.len || cells !== job.cells) return 0;
        HEAPF32.set(job.a, aPtr >> 2);
        HEAPF32.set(job.b, bPtr >> 2);
        HEAPF64.set(job.cs, csPtr >> 3);
        HEAPF64.set(job.ch, chPtr >> 3);
        var t = totalsPtr >> 3;
        HEAPF64[t] = job.samplesA;
        HEAPF64[t + 1] = job.samplesB;
        HEAPF64[t + 2] = job.hits;
        HEAPF64[t + 3] = job.results;
        return 1;
    },

    // Importance table for the next batches of the job (BuddhabrotCellTable: Prob, Alias, Weight).
    YAFE_Buddha_SetTable: function (jobId, version, probPtr, aliasPtr, weightPtr, cells) {
        var job = YAFEBB.jobs[jobId];
        if (!job || cells !== job.cells) return;
        var pf = probPtr >> 2, al = aliasPtr >> 2, wt = weightPtr >> 2;
        job.table = {
            cells: cells,
            prob: HEAPF32.slice(pf, pf + cells),
            alias: HEAP32.slice(al, al + cells),
            weight: HEAPF32.slice(wt, wt + cells)
        };
        job.tableKey = job.id + ':' + version;
        // A new table can make a sample much dearer: the next batches start small (see merge).
        job.batchSamples = Math.max(YAFEBB.minSamples, Math.round(job.batchSamples / 16));
    },

    // Worker milliseconds spent on the merged batches (all workers together).
    YAFE_Buddha_WorkerMs: function (jobId) {
        var job = YAFEBB.jobs[jobId];
        return job ? job.workerMs : 0;
    },

    // Stops the job and releases it. Batches still running are discarded when they come back.
    YAFE_Buddha_Cancel: function (jobId) {
        var job = YAFEBB.jobs[jobId];
        if (job) {
            job.state = 3;
            delete YAFEBB.jobs[jobId];
        }
        if (YAFEBB.active === jobId) YAFEBB.active = 0;
    }
};

autoAddDeps(YAFEBuddhabrotWorkersLib, '$YAFEBB');
mergeInto(LibraryManager.library, YAFEBuddhabrotWorkersLib);
