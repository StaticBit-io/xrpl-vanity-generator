// Metal Shading Language shim for the single-source kernel body. Keep in lockstep with
// cuda_shim.h and opencl_shim.h. MSL cannot take the body as it stands, so the host
// (XrplVanity.Gpu.Metal.MetalKernelSource) rewrites it before compiling it at run time:
//   * every pointer the body declares without GLOBAL or CONSTANT points at thread-private
//     memory, and MSL insists on saying so: it gains an explicit `thread`;
//   * each KERNEL function becomes an ordinary function taking the thread index first, and a
//     generated `kernel` entry point of the same name binds its parameters to [[buffer(i)]]
//     slots in parameter order (pointers as device buffers, scalars by constant reference),
//     so the host sets arguments by position exactly as the OpenCL backend does.
//   * fe_mul and fe_sqr are replaced by the 32-bit versions in metal_field.h.
// DEVICE functions are kept out of line. Compiled the way the other backends compile them,
// inlined into their callers, the field and point functions are miscompiled by Apple's GPU
// compiler on the M3 (macOS 27): live thread-private field elements read back as zero after a
// later fe_mul, so pt_dbl and pt_add return the wrong point although every field operation is
// right on its own. No compile option (optimization level, language version 2.4 to 3.2)
// avoids it; noinline does. GpuPointTests and GpuPipelineTests catch any return of it. The
// same defect is the likely cause of Apple's OpenCL failing every key.
// `using namespace metal` is deliberately absent: the body's names must not collide with the
// standard library's.
#include <metal_stdlib>

typedef uchar u8;
typedef uint u32;
typedef ulong u64;
typedef char i8;

#define KERNEL
#define DEVICE __attribute__((noinline))
#define DEVICE_INLINE static inline
#define GLOBAL device
#define CONSTANT constant
#define CONSTANT_TABLE constant
#define GLOBAL_ID() ((int)__gid)
#define U64_C(x) x##ul
#define ATOMIC_INC(p) metal::atomic_fetch_add_explicit((device metal::atomic_uint*)(p), 1u, metal::memory_order_relaxed)
