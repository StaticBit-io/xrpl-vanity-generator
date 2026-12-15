// Metal-only field multiplication and squaring, spliced in by MetalKernelSource in place of
// the body's fe_mul and fe_sqr. Same contract as the body's versions: inputs are any values
// below 2^256, the result is below 2^256 and congruent mod p = 2^255 - 19, and r may alias a
// or b. Why Metal gets its own:
//   * Apple GPUs have no 64-bit integer unit. The body's u64 column sums compile to emulated
//     64-bit adds; here every limb product is mul + mulhi on 32-bit registers and the column
//     sum is a 96-bit (c0, c1, c2) accumulator, which is what the hardware does natively.
//   * These two are the only field functions inlined into their callers (see metal_shim.h:
//     everything else stays out of line to avoid a compiler defect). Inlining the body's
//     u64 versions is miscompiled; these inline correctly, and that is worth about three
//     times the search rate on an M3.
// GpuFieldTests (including unreduced inputs) and GpuPipelineTests compare the result with
// BigInteger and the CPU deriver; MetalKernelSourceTests pins the splice itself.

// Adds the 64-bit product x * y into the 96-bit column accumulator (c0, c1, c2).
#define FE32_MAC(c0, c1, c2, x, y) do { \
    u32 mac_lo = (x) * (y); \
    u32 mac_hi = metal::mulhi((x), (y)); \
    c0 += mac_lo; mac_hi += (c0 < mac_lo) ? 1u : 0u; \
    c1 += mac_hi; c2 += (c1 < mac_hi) ? 1u : 0u; \
} while (0)

// r = t[0..8] + 38 * t[8..16] (mod 2^256 folded the same way): 2^256 == 38 (mod p).
static inline void fe32_fold(thread Fe* r, thread const u32* t)
{
    u32 o[8];
    u32 c = 0;                       // the column carry stays below 40
    for (int i = 0; i < 8; i++) {
        u32 lo = t[i + 8] * 38u;
        u32 hi = metal::mulhi(t[i + 8], 38u);
        u32 s = t[i] + lo; hi += (s < lo) ? 1u : 0u;
        s += c; hi += (s < c) ? 1u : 0u;
        o[i] = s;
        c = hi;
    }
    // Adding 38 * c can carry out of the top limb once; the 38 that carry folds back in
    // cannot carry again, because the value it lands on is then below 38 * 40.
    for (int pass = 0; pass < 2; pass++) {
        u32 add = c * 38u;
        for (int i = 0; i < 8; i++) {
            u32 s = o[i] + add;
            add = (s < add) ? 1u : 0u;
            o[i] = s;
        }
        c = add;
    }
    for (int i = 0; i < 8; i++) r->v[i] = o[i];
}

// Product scanning: column k sums a[i] * b[k - i] for every i in range.
static inline void fe32_mul(thread Fe* r, thread const Fe* a, thread const Fe* b)
{
    u32 t[16];
    u32 c0 = 0, c1 = 0, c2 = 0;
    for (int k = 0; k < 15; k++) {
        int lo = k < 8 ? 0 : k - 7;
        int hi = k < 8 ? k : 7;
        for (int i = lo; i <= hi; i++) FE32_MAC(c0, c1, c2, a->v[i], b->v[k - i]);
        t[k] = c0; c0 = c1; c1 = c2; c2 = 0;
    }
    t[15] = c0;
    fe32_fold(r, t);
}

// As fe32_mul with b = a: each off-diagonal product a[i] * a[k - i] (i < k - i) is summed
// once and doubled, then the diagonal square of the column is added.
static inline void fe32_sqr(thread Fe* r, thread const Fe* a)
{
    u32 t[16];
    u32 c0 = 0, c1 = 0, c2 = 0;
    for (int k = 0; k < 15; k++) {
        int lo = k < 8 ? 0 : k - 7;
        u32 d0 = 0, d1 = 0, d2 = 0;
        for (int i = lo; i < k - i; i++) FE32_MAC(d0, d1, d2, a->v[i], a->v[k - i]);
        d2 = (d2 << 1) | (d1 >> 31);
        d1 = (d1 << 1) | (d0 >> 31);
        d0 <<= 1;
        if ((k & 1) == 0) FE32_MAC(d0, d1, d2, a->v[k >> 1], a->v[k >> 1]);
        c0 += d0; u32 cy = (c0 < d0) ? 1u : 0u;
        c1 += cy; u32 cy2 = (c1 < cy) ? 1u : 0u;
        c1 += d1; cy2 += (c1 < d1) ? 1u : 0u;
        c2 += d2 + cy2;
        t[k] = c0; c0 = c1; c1 = c2; c2 = 0;
    }
    t[15] = c0;
    fe32_fold(r, t);
}
