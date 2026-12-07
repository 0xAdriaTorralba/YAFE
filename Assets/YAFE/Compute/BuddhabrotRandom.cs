namespace YAFE.Compute {

    /// <summary>
    /// Deterministic random numbers for the orbit sampler: xoshiro128** (32-bit words, so the JS Web Worker port in
    /// YAFEBuddhabrotWorkers.jslib gives the same numbers with Math.imul). Every batch of samples has its own stream,
    /// seeded from the job seed and the batch number, so a batch gives the same samples on any thread and in the
    /// browser.
    /// </summary>
    public struct BuddhabrotRandom {

        private uint s0, s1, s2, s3;

        private const uint Golden = 0x9E3779B9u;

        /// <summary>The stream of one batch.</summary>
        public static BuddhabrotRandom ForBatch(uint seed, uint batch) {
            uint x = seed ^ Mix(batch + Golden);
            BuddhabrotRandom r;
            r.s0 = Mix(x + Golden);
            r.s1 = Mix(x + 0x3C6EF372u);   // 2 * Golden (mod 2^32)
            r.s2 = Mix(x + 0xDAA66D2Bu);   // 3 * Golden
            r.s3 = Mix(x + 0x78DDE6E4u);   // 4 * Golden
            if ((r.s0 | r.s1 | r.s2 | r.s3) == 0u) r.s0 = 1u;
            return r;
        }

        /// <summary>MurmurHash3 finaliser: a bijective mix of 32 bits.</summary>
        public static uint Mix(uint h) {
            h ^= h >> 16;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }

        public uint NextUInt() {
            uint result = Rotl(s1 * 5u, 7) * 9u;
            uint t = s1 << 9;
            s2 ^= s0;
            s3 ^= s1;
            s1 ^= s2;
            s0 ^= s3;
            s2 ^= t;
            s3 = Rotl(s3, 11);
            return result;
        }

        /// <summary>Uniform in [0, 1): 32 random bits times 2^-32 (exact in double, the same in JS).</summary>
        public double NextDouble() {
            return NextUInt() * (1.0 / 4294967296.0);
        }

        private static uint Rotl(uint x, int k) {
            return (x << k) | (x >> (32 - k));
        }
    }
}
