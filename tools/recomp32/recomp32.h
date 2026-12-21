/*
 * recomp32.h - the machine the recompiled 32-bit DOS/4GW program runs on.
 *
 * Slipstream 5000 is a Watcom C/C++32 program loaded by DOS/4GW into one flat 32-bit
 * address space: every stored pointer is a linear address, there is no segment
 * operator and calls use the Watcom register convention.  The generated C therefore
 * needs what the 16-bit project's cpu16.h provided, minus segmentation:
 *
 *   - one flat memory image (g_mem) addressed by linear address;
 *   - the register file, addressed the way Ghidra numbers the x86 registers, so that
 *     AL/AH/AX/EAX alias automatically (little endian):
 *
 *       EAX=0x000 ECX=0x004 EDX=0x008 EBX=0x00c ESP=0x010 EBP=0x014 ESI=0x018 EDI=0x01c
 *       ES=0x100 CS=0x102 SS=0x104 DS=0x106 FS=0x108 GS=0x10a
 *       CF=0x200 PF=0x202 AF=0x204 ZF=0x206 SF=0x207 TF=0x208 IF=0x209 DF=0x20a OF=0x20b
 *       eflags=0x280 EIP=0x284
 *       FPU control/status/tag word 0x10a0/0x10a2/0x10a4, C0..C3 at 0x1090..0x1093
 *
 *   - the x87 register stack.  Ghidra expands the x87 stack rotation into explicit
 *     COPY ops among ST0..ST7, so the eight registers are plain storage; they live in
 *     g_st[] (fpu_t) rather than in g_regs because no 32-bit compiler has a 10-byte
 *     scalar.  fpu_t is long double where the compiler has one and double otherwise
 *     (MSVC); the only x87 code in the program is a 64-bit integer square root, so the
 *     narrower type is noted in tools/README.md instead of being emulated.
 *
 * This header is the contract between the emitted code and the runtime.  The runtime
 * that satisfies it today is runtime32.c (a headless harness); the Unity port
 * implements the same names in C# or in native code.
 */
#ifndef SLIPSTREAM_RECOMP32_H
#define SLIPSTREAM_RECOMP32_H

#include <stdint.h>
#include <stddef.h>
#include <string.h>

/* The image is 0x7A69F bytes (obj1 0x10000..0x6D4C3, obj2 0x6F000..0x6F485,
 * obj3 0x70000..0x7A69F).  The rest is the DPMI heap the game asks for through
 * INT 31h 0501h: it allocates an 8 MiB block (0x7F4000 bytes at 0x0080B000) for its
 * resources and one of its walkers writes a little past the end of it, so a 16 MiB
 * machine put that write just beyond the top of RAM (0x01000014) and ended the run.
 * 64 MiB leaves the same layout the game computes and room after the block. */
#define GUEST_RAM_SIZE (64u << 20)

#if defined(_MSC_VER)
typedef double fpu_t;
#else
typedef long double fpu_t;
#endif

extern uint8_t  g_mem[GUEST_RAM_SIZE];
/* 0x1200 covers the architectural registers; the tail is scratch for the wider
 * registers (XMMn_Qb at 0x1280..) that bodies recovered from pointer tables decode out
 * of what is really data - storing there keeps the translation total. */
extern uint8_t  g_regs[0x1400];
extern fpu_t    g_st[8];
extern int      g_iflag;          /* CLI/STI, delivered by host_poll() */
extern uint32_t g_entry;          /* re-entry offset for call_near() into a body */

#define R8(o)  (*(uint8_t  *)(g_regs + (o)))
#define R16(o) (*(uint16_t *)(g_regs + (o)))
#define R32(o) (*(uint32_t *)(g_regs + (o)))
#define R64(o) (*(uint64_t *)(g_regs + (o)))

/* ---- flat memory ------------------------------------------------------------- */
uint8_t  mem_read8(uint32_t a);uint16_t mem_read16(uint32_t a);
uint32_t mem_read32(uint32_t a);
uint64_t mem_read64(uint32_t a);
/* 6-byte access: the 48-bit far pointer a CALLF reads; a, b are byte copies */
uint64_t mem_read_n(uint32_t a, unsigned n);
void     mem_write8(uint32_t a, uint8_t v);
void     mem_write16(uint32_t a, uint16_t v);
void     mem_write32(uint32_t a, uint32_t v);
void     mem_write64(uint32_t a, uint64_t v);
void     mem_write_n(uint32_t a, unsigned n, uint64_t v);

#define MEM8(a)     mem_read8((uint32_t)(a))
#define MEM16(a)    mem_read16((uint32_t)(a))
#define MEM32(a)    mem_read32((uint32_t)(a))
#define MEM64(a)    mem_read64((uint32_t)(a))
#define MEMW8(a,v)  mem_write8((uint32_t)(a), (uint8_t)(v))
#define MEMW16(a,v) mem_write16((uint32_t)(a), (uint16_t)(v))
#define MEMW32(a,v) mem_write32((uint32_t)(a), (uint32_t)(v))
#define MEMW64(a,v) mem_write64((uint32_t)(a), (uint64_t)(v))

/* A selector's base.  Every selector the loader built for the program has base 0, so a
 * translated memory reference is an absolute address; a module the program loads at run
 * time lives at its own base, and the p-code's FS/GS offset register needs it. */
uint32_t seg_base(uint16_t selector);

/* ---- services the guest asks for --------------------------------------------- */
uint8_t port_in(uint16_t port);
void    port_out(uint16_t port, uint8_t value);/* INT 10h/11h/16h/21h/2Fh/31h/33h/4Bh: BIOS, DOS and the DOS/4GW DPMI host.  The
 * service reads and writes g_regs (and g_mem) exactly like the real handler: the
 * emitted code calls this instead of calling through the real-mode IVT. */
void    dos_int(uint8_t vector);
/* CALL FAR through a 48-bit pointer - DOS/4GW's real-mode callback path. */
void    call_far(uint32_t pointer_address);

/* ---- the addresses the machine owns ------------------------------------------ */
/* A few code addresses belong to the machine, not to the program: the default
 * timer handler a protected-mode client chains to is the BIOS tick (F000:FEA5),
 * reached through whatever vector was installed before its own.  The guest saves
 * that vector with INT 31h 0204h and patches a far jump with it, so the chain
 * arrives here as a jump to a linear address no translated body occupies; running
 * it is the machine's job (the BIOS tick counter, INT 1Ch, the EOI the chaining
 * handler delegated - and the IRET that gives the interrupt frame back). */
#define MACHINE_BIOS_TICK 0x000FFEA5u
int  guest_machine_handler(uint32_t offset);   /* 1 when it owned the address */

/* ---- control transfer -------------------------------------------------------- */
void call_near(uint32_t offset);   /* call a translated function / re-enter a body */
void bad_call(uint32_t offset);
void bad_entry(uint32_t offset);
/* EFLAGS as the machine sees it (the 0x280 dword) and back into the condition-code bytes
 * the emitted code reads.  POPFD and IRETD are the two instructions that put a whole dword
 * back, and Ghidra models EFLAGS as one register - so the emitter calls this after its own
 * write, and the delivery path calls it to restore the interrupted code's flags. */
uint32_t guest_flags(void);
void set_guest_flags(uint32_t f);
/* Where the guest expects time to pass (loop heads).  Timer and keyboard interrupts
 * are delivered from here, never in the middle of a comparison. */
void host_poll(void);

/* A REP string instruction is one instruction: its element loop is p-code, so no poll
 * belongs inside it, and no interrupt can be taken before it finishes.  What it does cost
 * is hardware time, charged in one go once the loop has run, at the rate in runtime32.c. */
void host_rep_charge(uint32_t elements, unsigned element_bytes);
void host_call_check(uint32_t target, uint32_t esp_in);

/* A body that has no instruction at its end and no body to continue in returns to its
 * caller; when the program actually walks into such an address the hole is a real defect
 * (a translation boundary, not data), so the emitted C reports it.  One line per address;
 * nothing in the machine state changes. */
void host_fell_off(uint32_t addr);

/* x86 raises #DE on a zero divisor; the harness reports it and returns 0 so the
 * surrounding expression stays defined. */
uint64_t guest_div_zero(void);

/* ---- x87 --------------------------------------------------------------------- */
fpu_t fpu_from_i32(int32_t v);
fpu_t fpu_from_i64(int64_t v);
fpu_t fpu_from_f32(uint32_t bits);
fpu_t fpu_from_f64(uint64_t bits);
int32_t fpu_to_i32(fpu_t v);       /* FISTP dword: truncate toward zero */
int64_t fpu_to_i64(fpu_t v);
fpu_t fpu_sqrt(fpu_t v);
fpu_t fpu_round(fpu_t v);          /* FRNDINT: round per the control word */
fpu_t fpu_abs(fpu_t v);
fpu_t fpu_ceil(fpu_t v);
fpu_t fpu_floor(fpu_t v);
int   fpu_isnan(fpu_t v);
fpu_t fpu_scale(fpu_t v, fpu_t st1);   /* FSCALE */
fpu_t fpu_log2(fpu_t v);               /* the log2 the transcendentals are built from */
fpu_t fpu_exp2m1(fpu_t v);             /* F2XM1: 2^v - 1 */
fpu_t fpu_atan2(fpu_t y, fpu_t x);     /* FPATAN: atan2(st1, st0) */
fpu_t fpu_sin(fpu_t v);                /* FSIN */
fpu_t fpu_cos(fpu_t v);                /* FCOS */
fpu_t fpu_tan(fpu_t v);                /* FPTAN: the tangent, then a 1.0 push */
fpu_t fpu_fmod(fpu_t a, fpu_t b);      /* FPREM/FPREM1 */
void  fpu_free(void);              /* FFREE: tag word bookkeeping only */
void  fpu_store80(fpu_t v, uint32_t a);
fpu_t fpu_load80(uint32_t a);

/* Portable population count: Ghidra computes PF as POPCOUNT(x & 0xff) & 1. */
static inline uint32_t guest_popcount(uint32_t v)
{
    v = v - ((v >> 1) & 0x55555555u);
    v = (v & 0x33333333u) + ((v >> 2) & 0x33333333u);
    return (((v + (v >> 4)) & 0x0F0F0F0Fu) * 0x01010101u) >> 24;
}

/* ---- guarded arithmetic ------------------------------------------------------- */
static inline uint32_t udiv32(uint32_t a, uint32_t b) { return b ? a / b : (uint32_t)guest_div_zero(); }
static inline uint32_t urem32(uint32_t a, uint32_t b) { return b ? a % b : (uint32_t)guest_div_zero(); }
static inline int32_t  sdiv32(int32_t a, int32_t b)   { return b ? a / b : (int32_t)guest_div_zero(); }
static inline int32_t  srem32(int32_t a, int32_t b)   { return b ? a % b : (int32_t)guest_div_zero(); }
static inline uint64_t udiv64(uint64_t a, uint64_t b) { return b ? a / b : guest_div_zero(); }
static inline uint64_t urem64(uint64_t a, uint64_t b) { return b ? a % b : guest_div_zero(); }
static inline int64_t  sdiv64(int64_t a, int64_t b)   { return b ? a / b : (int64_t)guest_div_zero(); }
static inline int64_t  srem64(int64_t a, int64_t b)   { return b ? a % b : (int64_t)guest_div_zero(); }

/* ---- bit casts ---------------------------------------------------------------- */
static inline uint32_t f32_bits(float f)    { uint32_t u; memcpy(&u, &f, 4); return u; }
static inline float    bits_f32(uint32_t u) { float f;    memcpy(&f, &u, 4); return f; }
static inline uint64_t f64_bits(double d)   { uint64_t u; memcpy(&u, &d, 8); return u; }
static inline double   bits_f64(uint64_t u) { double d;   memcpy(&d, &u, 8); return d; }

/* ---- the host's frame boundary -------------------------------------------------
 * The guest's frame is its own: FUN_0002CB82 waits for the VGA status register's retrace
 * bit to rise, and everything else in a frame happens between two of those edges.  A host
 * that wants to step the machine one frame at a time (the Unity plugin, plugin32.c) sets
 * this hook; port_in() calls it on the rising edge of the retrace bit (bit 3 of 0x3DA).
 * The harness leaves it null and snapshots by poll count instead. */
extern void (*g_frame_hook)(void);

/* A poll boundary, for a host that must be able to stop the guest from *any* loop it runs -
 * not only from the frame hook above.  The program does not always come back to the retrace
 * wait (a screen that waits on the keyboard or the timer keeps polling without reading 0x3DA),
 * so a closure that depended on g_frame_hook alone could never reclaim such a thread.  Called
 * from host_poll() every POLL_HOOK_STRIDE polls; the harness leaves it null.
 *
 * POLL_HOOK_STRIDE has to be small enough that a closing host waits a fraction of a
 * millisecond: the machine's own rate is about 10 M polls a second in the plugin. */
#define POLL_HOOK_STRIDE 1024u
extern void (*g_poll_hook)(void);

/* The machine's clock, owned by the runtime (runtime32.c): polls executed and the virtual
 * microseconds the device models derive their rates from. */
unsigned long long host_polls(void);
unsigned long long host_virtual_us(void);
/* A fixture (and a fresh host session) starts the machine's clock at a chosen point; every device
 * model derives its rate from these two numbers. */
void host_set_clock(unsigned long long polls, unsigned long long vt_us);

/* ---- host controls the harness also exposes programmatically --------------------
 * The harness builds these lists from SLIP_PRESS / SLIP_MOUSE / SLIP_POKE; the plugin host
 * calls the same functions so its script is the same script (docs: tools/README.md). */
int  press_add(unsigned long long at, unsigned long long release_at, unsigned scan);
int  mouse_add(unsigned long long at, int event, int dx, int dy);
int  poke_add(unsigned long long at, uint32_t addr, unsigned len, unsigned value);
/* A replay starts mid-run: a script event whose poll has already passed was delivered to
 * the machine the fixture was recorded from, and the fixture carries its effect.  Drop it,
 * or the replay delivers the whole past schedule again at its first poll.  A press still
 * held across the start keeps its break (the fixture has the key down). */
void input_skip_before(unsigned long long polls);
/* One scan code through the machine's keyboard path (the INT 15h hook, then the BIOS
 * buffer) - what IRQ1 delivers.  Only the host thread may call it. */
void guest_key(uint8_t scan);
/* The boot sequence main() runs once the image is in g_mem: registers, the device models
 * and the resource root.  `res_root` NULL means SLIP_RES. */
int  machine_prepare(const char *res_root);
/* Fills a version-2 simulation-state record (simstate.h, SIM_RECORD_SIZE bytes) from the
 * machine as it stands. */
void simstate_build(uint8_t *record);

/* The interrupt gates and the timer's counters (runtime32.c), for a host whose guest clock
 * stopped: out[] = { IF, in a handler, no-irq switch, ticks reported, ticks delivered, the
 * PIT divisor the guest programmed, its reload count, the guest's clock [0x12e54] }. */
#define RUNTIME_IRQ_STATE_WORDS 8
int  runtime_irq_state(int *out);
/* Re-arms the gates for a machine entered at a body with a host-built stack (the fixture
 * boot): interrupts are enabled at a frame boundary by construction. */
void runtime_irq_reset(void);

/* The gameport at 0x201 (runtime32.c).  gameport_set_stick puts one of the two sticks at a
 * position in the guest's own axis units (±0x4000: axis 1 positive right, axis 2 positive
 * down); gameport_calibrate marks both sticks calibrated in the guest's block at 0x1FBE8 and
 * writes the ranges that normalise the counts the model produces back to that position. */
void gameport_set_stick(int port, int axis1, int axis2);
void gameport_calibrate(void);

/* The 8253's programmed channel-0 divisor and its reload count (pit.c), for the same report. */
unsigned pit_divisor_now(void);
unsigned long long pit_wrap_count(void);

/* The sound module's one-shot voices and listener as the machine's own play pass
 * (FUN_0004b4db) saw them: 20 voices of 0x14 bytes (0x4b0f0) followed by the 0x18-byte
 * listener block (0x4b644).  The race loop registers a frame's sounds earlier in the frame and
 * clears the table right after the play, so the parked frame never shows them - a host that
 * presents the sound reads this.  Returns the bytes written, 0 before the first play pass. */
#define RUNTIME_SOUND_STATE_BYTES (20 * 0x14 + 0x18)
int runtime_sound_state(void *dst, int len);

/* The harness exits at DOS termination and at its poll budget; a plugin host owns the
 * process and parks its guest thread instead.  runtime32.c calls this when set. */
extern void (*g_plugin_terminate)(const char *why);

/* ---- instrumentation hooks ---------------------------------------------------- */
/* ENTRY(addr) is called on entry to every translated function: the runtime records it
 * for the call trace (`--log-calls`) and for state fixtures.  A no-op hook is valid. */
void guest_entry(uint32_t addr);
/* the track fill probe (runtime32.c): called from the generated bodies at the fill sites */
void fill_probe(const char *tag, unsigned a, unsigned b, unsigned c);
void pattern_probe(unsigned table, unsigned count);
void gen_probe(unsigned edi, unsigned esi, unsigned eax_, unsigned ecx, unsigned ebx);
void light_probe(const char *tag, unsigned a, unsigned b, unsigned c);
#define ENTRY(a) guest_entry(a)

/* A store made by anything other than the translated code (the driver interpreter, the
 * DOS read service): visible to GUEST_WATCH / SLIP_WATCH_VALUE like any other store. */
void guest_store(uint32_t a, unsigned n, uint64_t v);
void guest_touch(uint32_t a, unsigned n);
/* ... and a load the same way, so GUEST_WATCH_READ names the interpreter's reads. */
void guest_load(uint32_t a, unsigned n, uint64_t v);

/* The instruction the interpreter is about to execute, so traces made by services it
 * calls (port I/O, DOS) name the module's own address rather than the translated
 * function that entered it. */
void guest_pc(uint32_t linear);

#endif /* SLIPSTREAM_RECOMP32_H */
