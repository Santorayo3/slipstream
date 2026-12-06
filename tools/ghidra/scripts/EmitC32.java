// Slipstream: translate the whole 32-bit DOS/4GW program from Ghidra p-code to C.
//
// The 32-bit sibling of EmitC.java (kept next to it as the 16-bit reference).  What
// differs, and why:
//
//   * one flat address space.  Every pointer is a linear address; Ghidra hands loads
//     and stores over the "ram" space (id 0x1a1) and uses ram-space varnodes as
//     memory operands directly (COPY out=ram:0x71882, FLOAT2FLOAT in=ram:0x23534).
//     The emitter therefore reads a ram varnode as MEMn(addr) and writes one as
//     MEMWn(addr, value); there is no segment operator to emit.
//
//   * Watcom register calling convention.  Arguments already live in EAX/EDX/EBX/ECX
//     as far as the p-code is concerned - a call is a CALL of a target address and the
//     callee reads its arguments from the registers - so no argument marshalling is
//     emitted.  What does have to be emitted is the stack traffic around a call: the
//     CALL p-code pushes the return address (ESP -= 4, STORE) and the RET pops it
//     (LOAD EIP, ESP += 4) plus the Watcom callee-pop of stack arguments (RET n).  Both
//     sides are emitted, so the guest stack stays balanced.
//
//   * INT is a modelled service.  Ghidra lifts `INT n` to CALLOTHER swi(n) followed by
//     a CALLIND through the *real-mode IVT*; in the flat image that call target is
//     meaningless (and on real DOS/4GW the vector is redirected to the extender).  The
//     emitter turns the instruction into dos_int(n) and drops the p-code.
//
//   * x87.  Only 30 x87 instructions exist in the whole program (a 64-bit integer
//     square root helper, a float compare, FNINIT/FSTCW/FLDCW).  Ghidra expands the
//     stack rotation into plain COPYs among ST0..ST7 and expresses the arithmetic as
//     FLOAT_* / INT2FLOAT / FLOAT2FLOAT / TRUNC / ROUND p-code, so the emitter maps the
//     ST registers to g_st[] and every float op to a runtime helper in recomp32.h.
//
// Output: a header with one declaration per function, a dispatch unit (g_fns[] plus
// call_near/jump_to) and N parts of functions, so a 111 000-instruction translation
// stays compilable and readable.
//
//   arg0 = output directory
//   arg1 = base name (files are <base>_recomp.h, <base>_recomp.c, <base>_pNNN.c)
//   arg2 = entry function address (hex, default 0x63978)
//   arg3 = functions per output file (default 192)
//
//@category Slipstream
import ghidra.app.cmd.disassemble.DisassembleCommand;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.address.AddressSpace;
import ghidra.program.model.lang.Register;
import ghidra.program.model.listing.CodeUnit;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.mem.MemoryAccessException;
import ghidra.program.model.mem.MemoryBlock;
import ghidra.program.model.pcode.PcodeOp;
import ghidra.program.model.pcode.Varnode;
import ghidra.program.model.scalar.Scalar;
import java.io.BufferedWriter;
import java.io.File;
import java.io.FileWriter;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.TreeSet;

public class EmitC32 extends GhidraScript {

    /* size -> C type.  Ghidra also produces 3-byte and 6-byte temporaries (the segment
     * limit instruction) and 10-byte x87 values; the former are widened, the latter is
     * the runtime's floating-point scalar. */
    static String ctype(int size) {
        switch (size) {
            case 1: return "uint8_t";
            case 2: return "uint16_t";
            case 3: case 4: return "uint32_t";
            case 6: case 8: return "uint64_t";
            case 10: return "fpu_t";
            default: return "uint8_t";
        }
    }

    static String stype(int size) {
        switch (size) {
            case 1: return "int8_t";
            case 2: return "int16_t";
            case 3: case 4: return "int32_t";
            case 6: case 8: return "int64_t";
            default: return "int64_t";
        }
    }

    // ---- per-function state ----------------------------------------------------
    final StringBuilder body = new StringBuilder();
    Map<String, Integer> uniqueVars = new LinkedHashMap<>();
    Set<Long> branchTargets = new TreeSet<>();
    Set<Long> labels = new TreeSet<>();      /* branchTargets + the entry itself */
    Set<Long> loopHeads = new TreeSet<>();
    Set<Long> funcAddrs = new TreeSet<>();
    Set<Long> functionEntries = new TreeSet<>();
    long functionEntry, functionEnd;
    String currentFunctionName;
    /* instructions decoded at a function entry whose head the analysis left as data */
    final Map<Long, List<Instruction>> heads = new LinkedHashMap<>();
    /* function entry -> the address the entry list proves it really starts at (fillBodyHeads) */
    final Map<Long, Long> headRebase = new LinkedHashMap<>();
    /* the addresses tools/ghidra/extra32.txt names: the running program proved them to be
     * instruction starts, so they outrank a function entry the analysis put inside them */
    final Set<Long> extraAddrs = new TreeSet<>();

    /* One emitted function: a Ghidra Function, or a run of instructions that the listing
     * decodes but no function body contains (see orphanBodies()). */
    static final class Body {
        final long entry; final String name; final long bytes; final List<Instruction> insns;
        Body(long entry, String name, long bytes, List<Instruction> insns) {
            this.entry = entry; this.name = name; this.bytes = bytes; this.insns = insns;
        }
    }

    // ---- statistics ------------------------------------------------------------
    int opCount, insnCount, fallThroughs, cutShort, cutShortDead, cutShortDeadOrphan, auxMissing,
        afEmitted, intSites,
        indirectCalls, computedJumps, x87Insns, farCalls, farJumps, relBranchInsns, orphanInsns,
        filledInsns, clearedBlockers, extraInsns, repStringOps, headInsns, pushSegFills, eflagsFills;
    int[] intVectors = new int[256];
    Map<String, Integer> unsupported = new TreeMap<>();

    /* SLEIGH labels inside one instruction's own p-code.  Instructions the x86 spec writes
     * with labels - BSR/BSF/... use <start>/<done> - reach us as a BRANCH/CBRANCH whose
     * target varnode is in the *constant* space instead of ram: the value is the number of
     * p-code operations from the branching op to the labelled one (BSR's three branches are
     * at op 3/6/8 and name +6, +3 and -4, i.e. ops 9, 9 and 4).  These are intra-instruction
     * jumps, so they become labels in the instruction's emitted body; sending them to
     * jump_to(6) made the first BSR in FUN_00033668 jump to 0xfffffffc. */
    Map<PcodeOp, Long> relBranch = new java.util.IdentityHashMap<>();
    long relBranchInsn;

    static final int AUX_NONE = 0, AUX_ADD = 1, AUX_ADC = 2, AUX_SUB = 3, AUX_SBB = 4,
                     AUX_INC = 5, AUX_DEC = 6, AUX_NEG = 7;

    // =========================================================================
    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File outDir = new File(a[0]);
        String base = a[1];
        long entry = a.length > 2 ? Long.decode(a[2]) : 0x63978L;
        int partSize = a.length > 3 ? Integer.parseInt(a[3]) : 192;
        outDir.mkdirs();

        // ---- decode the bytes the analysis left undefined --------------------
        // The analysis leaves holes: FUN_0005bc2a's body covers 0x5BC81..0x5BC85, but
        // those bytes are still "??", so the body can be shorter than its own address
        // set, and a computed call into the hole (the guest calls 0x5BC81 through a
        // 3-byte jump table) finds nothing to enter.  The LE loader marks the blocks
        // executable, so a linear sweep over their undefined bytes recovers the
        // boundaries; bytes the analysis defined (data, existing code) are left alone.
        filledInsns = fillCodeHoles();
        extraInsns = extraEntries();
        headInsns = fillBodyHeads();

        // One C function per entry address: Ghidra can hold two Function objects at the
        // same address (a real function and a thunk recovered later), and emitting both
        // defines fn_XXXXXXXX twice.
        java.util.Map<Long, Function> byEntry = new java.util.LinkedHashMap<>();
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            long e = f.getEntryPoint().getOffset();
            Function prev = byEntry.get(e);
            if (prev == null || f.getBody().getNumAddresses() > prev.getBody().getNumAddresses())
                byEntry.put(e, f);
        }
        List<Function> functions = new ArrayList<>(byEntry.values());
        for (Function f : functions) functionEntries.add(f.getEntryPoint().getOffset());

        // ---- one Body per emitted function, plus the code no body contains -----
        ghidra.program.model.address.AddressSet covered = new ghidra.program.model.address.AddressSet();
        List<Body> bodies = new ArrayList<>();
        for (Function f : functions) {
            covered.add(f.getBody());
            long bodyEntry = f.getEntryPoint().getOffset();
            Long rebased = headRebase.get(bodyEntry);
            bodies.add(new Body(rebased != null ? rebased : bodyEntry, f.getName(),
                                f.getBody().getNumAddresses(), instructionsOf(f.getBody())));
        }
        /* A body whose entry byte was not an instruction keeps the instructions decoded
         * at its head (fillBodyHeads): a CALL enters at the entry, so they are part of the
         * body even though the analysis' address set does not hold them. */
        for (int k = 0; k < bodies.size(); k++) {
            Body b = bodies.get(k);
            List<Instruction> head = heads.get(b.entry);
            if (head == null || head.isEmpty() || b.insns.isEmpty()) continue;
            long first = b.insns.get(0).getAddress().getOffset();
            List<Instruction> merged = new ArrayList<>();
            for (Instruction i : head)
                if (i.getMaxAddress().getOffset() < first) merged.add(i);
            if (merged.isEmpty()) continue;
            merged.addAll(b.insns);
            bodies.set(k, new Body(b.entry, b.name, b.bytes, merged));
        }
        for (List<Instruction> h : heads.values())
            for (Instruction i : h) covered.add(i.getAddress());
        bodies.addAll(orphanBodies(covered));

        // ---- one emitted body per contiguous run ------------------------------
        // A function's body can be non-contiguous, and its entry is not necessarily in the
        // first range: FUN_0005BC74's body is [[0x5BC14,0x5BC18],[0x5BC74,0x5BC79]].  The
        // instructions were emitted in address order, so *entering* the function ran the
        // 0x5BC14 block - `JMP 0x5BB8F` - and the entry's own code, emitted after it, was
        // unreachable: the guest never executed the `SAR EDX,1 / JNC` at 0x5BC74, EDX never
        // counted down, and the dispatch loop never terminated.  Every run is its own body
        // now, so a CALL always starts at the address the machine calls, and a range that
        // begins before the entry is reachable through g_insns.
        List<Body> split = new ArrayList<>();
        for (Body b : bodies) split.addAll(splitRanges(b));
        bodies = split;
        for (Body b : bodies)
            if (!b.insns.isEmpty() && b.insns.get(0).getAddress().getOffset() != b.entry)
                println("EmitC32: body 0x" + Long.toHexString(b.entry) + " starts at 0x"
                        + Long.toHexString(b.insns.get(0).getAddress().getOffset()));
        bodies.sort((x, y) -> Long.compare(x.entry, y.entry));

        // ---- header ---------------------------------------------------------
        StringBuilder decls = new StringBuilder();
        for (Body b : bodies) decls.append(String.format("void fn_%08x(void);\n", b.entry));

        // Instructions a call or a computed jump can land on.  A *range* per function is
        // not enough: the analysis leaves non-contiguous and overlapping bodies (0x5BC14
        // is a chunk of the 222-byte FUN_0005BB6E split into an object entered at 0x5BC74,
        // and fn_0005BC1D's range spans 0x5BC24, which is its own function entry), so an
        // address is resolved against the instruction each body actually emitted.
        java.util.TreeSet<Long> fnEntries = new java.util.TreeSet<>();
        for (Body b : bodies) fnEntries.add(b.entry);
        java.util.TreeMap<Long, Long> insnFn = new java.util.TreeMap<>();
        for (Body b : bodies)
            for (Instruction i : b.insns) {
                long ia = i.getAddress().getOffset();
                if (ia == b.entry || fnEntries.contains(ia) || insnFn.containsKey(ia)) continue;
                insnFn.put(ia, b.entry);
            }

        StringBuilder dispatch = new StringBuilder();
        dispatch.append("uint32_t g_tail;   /* tail-transfer target set by a body that ends in a jump */\n\n");
        dispatch.append("/* Address -> function table.  A call or a computed jump may land in the\n");
        dispatch.append(" * middle of a body (the original code calls shared tails and switch tables), so\n");
        dispatch.append(" * the offset is kept in g_entry and the function re-enters at the matching label. */\n");
        dispatch.append("struct fn_entry { uint32_t start, end; void (*fn)(void); };\n");
        dispatch.append("static const struct fn_entry g_fns[] = {\n");
        for (Body b : bodies) {
            long s = b.entry;
            long e = b.insns.isEmpty() ? s : b.insns.get(b.insns.size() - 1).getMaxAddress().getOffset();
            dispatch.append(String.format("  { 0x%08xu, 0x%08xu, fn_%08x },\n", s, e, s));
        }
        dispatch.append("};\n\n");
        dispatch.append("/* exact function entry (the table is sorted by start address) */\n");
        dispatch.append("static const struct fn_entry *find_entry(uint32_t off)\n{\n");
        dispatch.append("  int lo = 0, hi = (int)(sizeof g_fns / sizeof g_fns[0]) - 1;\n");
        dispatch.append("  while (lo <= hi) {\n");
        dispatch.append("    int mid = (lo + hi) / 2;\n");
        dispatch.append("    if (off < g_fns[mid].start) hi = mid - 1;\n");
        dispatch.append("    else if (off > g_fns[mid].start) lo = mid + 1;\n");
        dispatch.append("    else return &g_fns[mid];\n");
        dispatch.append("  }\n");
        dispatch.append("  return 0;\n");
        dispatch.append("}\n\n");
        dispatch.append("/* every other instruction that a call or a computed jump can enter, with the\n");
        dispatch.append(" * function that emitted it: a range is not enough, because the analysis leaves\n");
        dispatch.append(" * non-contiguous and overlapping bodies (see the comment in EmitC32.java) */\n");
        dispatch.append("struct insn_entry { uint32_t off, fn; };\n");
        dispatch.append("static const struct insn_entry g_insns[] = {\n");
        for (java.util.Map.Entry<Long, Long> e : insnFn.entrySet())
            dispatch.append(String.format("  { 0x%08xu, 0x%08xu },\n", e.getKey(), e.getValue()));
        dispatch.append("};\n\n");
        dispatch.append("static const struct fn_entry *find_insn(uint32_t off)\n{\n");
        dispatch.append("  int lo = 0, hi = (int)(sizeof g_insns / sizeof g_insns[0]) - 1;\n");
        dispatch.append("  while (lo <= hi) {\n");
        dispatch.append("    int mid = (lo + hi) / 2;\n");
        dispatch.append("    if (off < g_insns[mid].off) hi = mid - 1;\n");
        dispatch.append("    else if (off > g_insns[mid].off) lo = mid + 1;\n");
        dispatch.append("    else return find_entry(g_insns[mid].fn);\n");
        dispatch.append("  }\n");
        dispatch.append("  return 0;\n");
        dispatch.append("}\n\n");
        dispatch.append("/* One invocation of a translated body, at its entry or at a re-entry offset. */\n");
        dispatch.append("static void enter(uint32_t off)\n{\n");
        dispatch.append("  const struct fn_entry *f;\n");
        dispatch.append("  if (guest_machine_handler(off)) return;\n");
        dispatch.append("  f = find_entry(off);\n");
        dispatch.append("  if (!f) f = find_insn(off);\n");
        dispatch.append("  if (!f) { bad_call(off); return; }\n");
        dispatch.append("  g_entry = (off != f->start) ? off : 0;\n");
        dispatch.append("  g_tail = 0;\n");
        dispatch.append("  f->fn();\n");
        dispatch.append("  g_entry = 0;\n");
        dispatch.append("}\n\n");
        dispatch.append("/* A jump is a tail transfer: the target must run in *this* frame, so that the\n");
        dispatch.append(" * RET it eventually reaches pops the return address of whoever called us.  A\n");
        dispatch.append(" * chain of jumps stays inside this loop - the program dispatches through tables\n");
        dispatch.append(" * of 3-byte JMP entries (0x5BBD9 + 3*i ran 15 600 entries in one poll), which\n");
        dispatch.append(" * would nest one C frame per transfer and overflow the host stack.  A body that\n");
        dispatch.append(" * ends in a jump stores the target in g_tail and returns; every frame that can\n");
        dispatch.append(" * observe g_tail resolves it before it continues. */\n");
        dispatch.append("static void jump_to(uint32_t off)\n{\n");
        dispatch.append("  for (;;) {\n");
        dispatch.append("    enter(off);\n");
        dispatch.append("    if (!g_tail) return;\n");
        dispatch.append("    off = g_tail;\n");
        dispatch.append("  }\n");
        dispatch.append("}\n\n");
        dispatch.append("/* A call: the callee's RET pops the return address this CALL pushed, so our\n");
        dispatch.append(" * caller's next instruction is where the guest continues - which is where this\n");
        dispatch.append(" * returns to once the chain the callee started has finished. */\n");
        dispatch.append("void call_near(uint32_t off)\n{\n");
        dispatch.append("  uint32_t esp_in = R32(0x010);\n");
        dispatch.append("  enter(off);\n");
        dispatch.append("  if (g_tail) { uint32_t t = g_tail; g_tail = 0; jump_to(t); }\n");
        dispatch.append("  host_call_check(off, esp_in);\n");
        dispatch.append("}\n\n");

        // ---- one slice of functions per output file --------------------------
        // The parts are separate translation units: the linker combines them with the
        // dispatch unit.  (Including them there as well would define every function
        // twice, which the linker rejects.)  Stale parts from an earlier run with more
        // functions must go, or the build compiles two copies of the same fn_.
        for (int old = 0; old < 1000; old++) {
            File stale = new File(outDir, String.format("%s_p%03d.c", base, old));
            if (stale.isFile()) stale.delete();
        }
        int part = 0, inPart = 0;
        PrintWriter pf = null;
        try {
            for (Body b : bodies) {
                if (pf == null) {
                    // Slice on a function boundary, not blindly every N functions: keep
                    // the output files in address order and each one self-contained.
                    String partPath = String.format("%s_p%03d.c", base, part);
                    pf = new PrintWriter(new BufferedWriter(new FileWriter(new File(outDir, partPath)), 1 << 20));
                    pf.println("/* generated by tools/ghidra/scripts/EmitC32.java - do not edit */");
                    pf.println("#include \"" + base + "_recomp.h\"");
                    pf.println();
                    inPart = 0;
                }
                pf.print(emitBody(b));
                inPart++;
                if (inPart >= partSize) {
                    pf.close();
                    pf = null;
                    part++;
                }
            }
        } finally {
            if (pf != null) pf.close();
        }

        try (PrintWriter h = new PrintWriter(new BufferedWriter(new FileWriter(new File(outDir, base + "_recomp.h")), 1 << 16))) {
            h.println("/* generated by tools/ghidra/scripts/EmitC32.java - do not edit */");
            h.println("#ifndef SLIPSTREAM_" + base.toUpperCase() + "_RECOMP_H");
            h.println("#define SLIPSTREAM_" + base.toUpperCase() + "_RECOMP_H");
            h.println("#include \"recomp32.h\"");
            h.println();
            h.print(decls);
            h.println();
            h.printf("#define RECOMP_ENTRY fn_%08x\n", entry);
            h.printf("#define RECOMP_ENTRY_ADDR 0x%08xu\n", entry);
            h.println("void call_near(uint32_t offset);");
            h.println("extern uint32_t g_tail;   /* set by a body that ends in a jump */");
            h.println("#endif");
        }

        try (PrintWriter c = new PrintWriter(new BufferedWriter(new FileWriter(new File(outDir, base + "_recomp.c")), 1 << 20))) {
            c.println("/* generated by tools/ghidra/scripts/EmitC32.java - do not edit */");
            c.println("#include \"" + base + "_recomp.h\"");
            c.println();
            c.print(dispatch);
        }

        // ---- report ---------------------------------------------------------
        StringBuilder r = new StringBuilder();
        r.append("# EmitC32 ").append(currentProgram.getName()).append('\n');
        r.append(String.format("functions        : %d in %d output file(s)%n", bodies.size(),
            new File(outDir, base + "_p000.c").exists() ? part + 1 : part));
        r.append(String.format("instructions     : %d%n", insnCount));
        r.append(String.format("p-code ops       : %d%n", opCount));
        r.append(String.format("fall throughs    : %d%n", fallThroughs));
        r.append(String.format("bodies cut short : %d continue at the next instruction, %d have nothing to"
            + " continue in (%d of them the end of an orphan run - a fragment, not a function body - so"
            + " %d function bodies end without a continuation)%n",
            cutShort, cutShortDead, cutShortDeadOrphan, cutShortDead - cutShortDeadOrphan));
        r.append(String.format("AF carry helpers : %d emitted, %d flag-setting instructions without an anchor%n",
            afEmitted, auxMissing));
        r.append(String.format("INT sites        : %d%n", intSites));
        for (int v = 0; v < 256; v++)
            if (intVectors[v] > 0) r.append(String.format("  int 0x%-2x        : %d%n", v, intVectors[v]));
        r.append(String.format("indirect calls   : %d%n", indirectCalls));
        r.append(String.format("computed jumps   : %d%n", computedJumps));
        r.append(String.format("relative branches: %d instruction(s) with an intra-p-code label%n", relBranchInsns));
        r.append(String.format("enterable insns  : %d besides the %d entries%n", insnFn.size(), bodies.size()));
        r.append(String.format("orphan code      : %d instruction(s) in no function body%n", orphanInsns));
        r.append(String.format("hole fill        : %d instruction(s) decoded in undefined bytes%n", filledInsns));
        r.append(String.format("blocked decode   : %d unreached instruction(s) dropped to recover a boundary%n", clearedBlockers));
        r.append(String.format("extra entries    : %d address(es) from tools/ghidra/extra32.txt decoded%n", extraInsns));
        r.append(String.format("body heads       : %d function entr(ies) decoded where the analysis had no instruction%n", headInsns));
        r.append(String.format("far calls        : %d%n", farCalls));
        r.append(String.format("far jumps        : %d%n", farJumps));
        r.append(String.format("rep string ops   : %d (charged as one instruction, no poll per element)%n", repStringOps));
        r.append(String.format("push sreg fills  : %d (the upper half of a pushed segment slot zeroed)%n", pushSegFills));
        r.append(String.format("eflags fills     : %d (POPFD/IRETD also set the condition-code bytes)%n", eflagsFills));
        r.append(String.format("x87 instructions : %d%n", x87Insns));
        if (!unsupported.isEmpty()) {
            r.append("unsupported ops  :\n");
            for (var e : unsupported.entrySet())
                r.append(String.format("  %-24s %d%n", e.getKey(), e.getValue()));
        } else {
            r.append("unsupported ops  : none\n");
        }
        try (PrintWriter w = new PrintWriter(new File(outDir, base + "-emit32.txt"), "UTF-8")) {
            w.print(r);
        }
        println(r.toString());
        println("EmitC32 -> " + outDir.getAbsolutePath());
    }

    // =========================================================================
    // contiguous runs
    /* Split a body into contiguous runs of instructions and put the run that holds the
     * entry first, so a CALL always starts at the address the machine calls.
     *
     * Both shapes occur.  FUN_0005bc74's body is [[0x5BC14,0x5BC18],[0x5BC74,0x5BC79]]:
     * the range *before* the entry used to be emitted first, so entering the function ran
     * the 0x5BC14 block (`JMP 0x5BB8F`) and the entry's own `SAR EDX,1 / JNC` was
     * unreachable - the dispatch loop then never counted down.  FUN_000639f0's body starts
     * one byte *after* its entry (the entry instruction is inside a stretch the orphan
     * sweep decoded as something else), and there the body keeps its declared entry as the
     * key and simply starts emitting at the first instruction it has, as before. */
    List<Body> splitRanges(Body b) {
        List<List<Instruction>> runs = new ArrayList<>();
        List<Instruction> cur = new ArrayList<>();
        long next = 0;
        for (Instruction i : b.insns) {
            long a = i.getAddress().getOffset();
            if (!cur.isEmpty() && a != next) { runs.add(cur); cur = new ArrayList<>(); }
            cur.add(i);
            next = i.getMaxAddress().getOffset() + 1;
        }
        if (!cur.isEmpty()) runs.add(cur);
        if (runs.isEmpty()) return new ArrayList<>(java.util.Collections.singletonList(b));

        long bytes = 0;
        for (List<Instruction> r : runs)
            for (Instruction i : r) bytes += i.getLength();

        int pick = -1;
        for (int k = 0; k < runs.size() && pick < 0; k++) {
            long f = runFirst(runs.get(k)), e = runEnd(runs.get(k));
            if (b.entry >= f && b.entry < e) pick = k;      /* the entry is in this run */
            else if (f > b.entry) pick = k;                 /* the entry is just before it */
        }
        if (pick < 0) pick = 0;

        List<Body> out = new ArrayList<>();
        List<Instruction> r = runs.get(pick);
        long f = runFirst(r);
        if (b.entry > f && b.entry < runEnd(r)) {
            int k = 0;
            while (r.get(k).getAddress().getOffset() != b.entry) k++;
            out.add(new Body(b.entry, b.name, bytes, new ArrayList<>(r.subList(k, r.size()))));
            out.add(new Body(f, b.name + String.format(" (head at 0x%08x)", f), bytes,
                             new ArrayList<>(r.subList(0, k))));
        } else {
            out.add(new Body(b.entry, b.name, bytes, r));
        }
        for (int k = 0; k < runs.size(); k++) {
            if (k == pick) continue;
            List<Instruction> rr = runs.get(k);
            long rf = runFirst(rr);
            out.add(new Body(rf, String.format("%s (part at 0x%08x)", b.name, rf), bytes, rr));
        }
        return out;
    }

    static long runFirst(List<Instruction> r) { return r.get(0).getAddress().getOffset(); }
    static long runEnd(List<Instruction> r) {
        return r.get(r.size() - 1).getMaxAddress().getOffset() + 1;
    }

    // =========================================================================
    // extra entries
    /* Addresses the running program proved to be code and the analysis left without an
     * instruction, one hex address per line in tools/ghidra/extra32.txt.  A gap shows itself
     * as `guest: call to 0xXXXXXXXX, which is not inside any translated function`: the
     * analysis decodes a message string that sits inside the code object as instructions,
     * so the function entry right behind the string's terminator never got one (0x24779 is
     * `PUSHAD` three bytes after "ResAddType - insufficient space ... type" ends).  Adding
     * the address here clears whatever the analysis put there and decodes from it; the
     * translation is then total over the code the program actually runs. */
    int extraEntries() {
        int n = 0;
        java.io.File f = new java.io.File("tools/ghidra/extra32.txt");
        if (!f.isFile()) return 0;
        var listing = currentProgram.getListing();
        java.util.List<String> lines;
        try {
            lines = java.nio.file.Files.readAllLines(f.toPath());
        } catch (java.io.IOException e) {
            println("extra32: cannot read " + f + ": " + e);
            return 0;
        }
        /* An entry's window is cleared to its own 31 bytes, so two entries closer together
         * than that overlap: processing 0x42bb6 after 0x42bd5 cleared the instruction the
         * earlier pass had just decoded at 0x42bd5, and the body at 0x42B9F then fell off the
         * end again.  Ascending order makes that impossible - every window starts at or
         * after the entries already handled - so the order of the file does not matter. */
        java.util.List<Long> addrs = new java.util.ArrayList<>();
        for (String line : lines) {
            line = line.replaceAll("#.*", "").trim();
            if (line.isEmpty()) continue;
            try { addrs.add(Long.parseLong(line.replaceFirst("^0[xX]", ""), 16)); }
            catch (NumberFormatException e) { println("extra32: bad address " + line); }
        }
        java.util.Collections.sort(addrs);
        for (long a : addrs) {
            extraAddrs.add(a);
            Address t = toAddr(a);
            MemoryBlock tb = currentProgram.getMemory().getBlock(t);
            if (tb == null || !tb.isExecute() || !tb.isInitialized()) {
                println(String.format("extra32: 0x%x is not in an executable block", a));
                continue;
            }
            /* The list is authoritative: an entry the program ran is a real instruction
             * boundary even when the analysis already has *an* instruction there, because
             * the one it has can start in the middle of the real instruction (0x26DE6 is
             * `JMP 0x26E5F`, two bytes, and the hole filler had decoded the bytes before it
             * as a `CS:`-prefixed instruction that swallowed it).  Clear the window and
             * decode from the entry, so the boundary is the program's, not the filler's.
             *
             * One DisassembleCommand is not enough: a linear sweep stops *at* a control
             * transfer, so decoding from 0x136A7 restored the 12-byte thunk and left the
             * function it calls (0x136B8 `PUSHAD`) without instructions - which silently
             * deleted its prologue and the `CALL 0x26F35` that fills EBX, and the run then
             * unlinked a node at pool+1.  Keep going while the window still has undefined
             * bytes. */
            Address end = t.add(31);
            listing.clearCodeUnits(t, end, false);
            decodeWindow(t, end, tb);
            if (listing.getInstructionAt(t) != null) {
                n++;
                filledInsns++;
                println(String.format("extra32: 0x%x decoded %s", a, listing.getInstructionAt(t)));
            } else {
                println(String.format("extra32: 0x%x did not decode", a));
            }
        }
        return n;
    }

    /* Decode every still-undefined byte in an executable, initialised block, one
     * instruction at a time from the current frontier.  Linear at each step, so the
     * instructions it makes never overlap each other or the ones the analysis decoded,
     * and a byte that does not decode is stepped over.  Defined code units (instructions
     * and data) are skipped: this only fills holes, it never re-interprets the analysis.
     *
     * A code unit that *contains* the frontier was decoded from a bad seed: it starts
     * before the address a linear walk reached, so it straddles a boundary the bytes do
     * not have.  Ghidra produced one at 0x29c66 (3D 8B 35 F8 9A - "CMP EAX,0x9AF8358B")
     * by decoding one byte late, which left 0x29C67 - the real `MOV ESI,[0x29AF8]` - with
     * no instruction of its own.  FUN_00029C58 then looked like a 15-byte function, the
     * emitted body returned at 0x29C67, and the timer callback never reached its pop
     * sequence at 0x29CA4: every tick left the interrupted code's ECX, EDX and EBX
     * clobbered, and the page blit that was interrupted walked off the end of RAM.
     * Clearing the straddling unit and decoding from the frontier restores the real
     * boundaries. */
    int fillCodeHoles() {
        int n = 0;
        var listing = currentProgram.getListing();
        for (MemoryBlock b : currentProgram.getMemory().getBlocks()) {
            if (!b.isExecute() || !b.isInitialized()) continue;
            Address a = b.getStart();
            while (a != null && a.compareTo(b.getEnd()) <= 0) {
                CodeUnit cu = listing.getCodeUnitContaining(a);
                if (cu != null && !listing.isUndefined(a, a)) {
                    if (cu.getMinAddress().compareTo(a) < 0) {
                        listing.clearCodeUnits(cu.getMinAddress(), cu.getMaxAddress(), false);
                        continue;                       /* straddles the frontier: re-decode */
                    }
                    a = cu.getMaxAddress().add(1);
                    continue;
                }
                boolean ok = new DisassembleCommand(a, new AddressSet(a, b.getEnd()), false)
                                 .applyTo(currentProgram, monitor);
                CodeUnit made = ok ? listing.getCodeUnitAt(a) : null;
                /* Undefined bytes are normally decoded.  They are refused when an
                 * instruction that starts *inside* the bytes the frontier needs is
                 * already there - and such an instruction was itself decoded from a wrong
                 * seed (0x29C69's one-byte `CLC` sits inside the real `MOV ESI,[0x29AF8]`
                 * at 0x29C67).  Dropping it and asking again is bounded and only ever
                 * removes code the analysis and this fill disagree about; FUN_00029C58
                 * then keeps its real length instead of ending at 0x29C67, so the timer
                 * callback reaches its pop sequence instead of leaving the interrupted
                 * code's ECX, EDX and EBX clobbered. */
                for (int tries = 0; made != null && !(made instanceof Instruction) && tries < 4
                                    && listing.isUndefined(a, a); tries++) {
                    Instruction blocker = null;
                    for (long p = a.getOffset() + 1; p < a.getOffset() + 16 && blocker == null; p++) {
                        if (p > b.getEnd().getOffset()) break;
                        CodeUnit u = listing.getCodeUnitAt(toAddr(p));
                        /* only code the analysis did not give to a function: deleting one of
                         * its instructions would empty part of a real body, and the fill
                         * that follows would put different boundaries there */
                        if (u instanceof Instruction && getFunctionContaining(u.getAddress()) == null)
                            blocker = (Instruction) u;
                    }
                    if (blocker == null) break;
                    listing.clearCodeUnits(blocker.getMinAddress(), blocker.getMaxAddress(), false);
                    clearedBlockers++;
                    new DisassembleCommand(a, new AddressSet(a, b.getEnd()), false)
                        .applyTo(currentProgram, monitor);
                    made = listing.getCodeUnitAt(a);
                }
                if (made != null && made instanceof Instruction) {
                    n++;
                    a = made.getMaxAddress().add(1);
                } else {
                    a = a.add(1);
                }
            }
        }
        return n;
    }

    // =========================================================================
    // function body
    /* A function's first instruction is not always at its entry.  The byte at 0x23538 is
     * `PUSH ESI`, the analysis had it as data while the body began at 0x23539, so the
     * emitted body never pushed: every call to FUN_00023538 came back with the return
     * address in ESI and four extra bytes off the guest stack.  Measured: the drawing
     * routine 0x5B597 calls it 0x22B40 -> 0x23538, and the stack slot that call returned
     * with held 0x5B4BE (the caller's EDI) instead of the saved ESI, so 0x25D80 received a
     * *data address* as a resource handle and the allocator walked a block header built
     * from it (0x464C5372 in EAX at 0x25A23).  A call enters at the entry, so the entry
     * byte is code: clear whatever code unit straddles it, decode from it, and keep going
     * while the next byte is still undefined - 0x47150's head is `PUSHAD`, and the byte
     * behind it (0x47151, `CMP [0x543F4],1`) needs its own decode too, otherwise the body
     * is one instruction and its POPAD (32 bytes of PUSHAD) is never reached.  The decoded
     * instructions are prepended to the body in run(); the analysis' address set is left
     * alone.  A body that starts after an instruction which *does* exist needs nothing -
     * find_insn() enters that instruction and the body continues through it (0x15C38). */
    int fillBodyHeads() {
        int n = 0;
        var listing = currentProgram.getListing();
        Set<Long> declared = new TreeSet<>();
        for (Function f : currentProgram.getFunctionManager().getFunctions(true))
            declared.add(f.getEntryPoint().getOffset());
        Set<Long> rebasedTargets = new TreeSet<>();
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            Address e = f.getEntryPoint();
            MemoryBlock b = currentProgram.getMemory().getBlock(e);
            if (b == null || !b.isExecute() || !b.isInitialized()) continue;
            if (listing.getInstructionAt(e) != null) continue;
            CodeUnit cu = listing.getCodeUnitContaining(e);
            /* An entry the analysis put *inside* an authoritative instruction is the
             * analysis' mistake, not the instruction's.  FUN_00035F0F starts four bytes
             * into the `MOV EBP,[EDI+0xD0]` that tools/ghidra/extra32.txt decodes at
             * 0x35F0B - the analysis missed the head and started late.  Clearing the
             * instruction and decoding from the entry would both invent `ADD [EAX],AL`
             * out of its tail and destroy the boundary the program ran; the body that
             * falls through into 0x35F0B was then left with nothing to continue in (the
             * single race stopped at poll 45 274 102 there).  The entry list wins: the
             * body is re-based onto the address the program proved.  A body that starts
             * after an instruction that *does* exist needs none of this - find_insn()
             * enters that instruction and the body continues through it (0x15C38). */
            if (cu instanceof Instruction && cu.getMinAddress().compareTo(e) < 0
                && extraAddrs.contains(cu.getMinAddress().getOffset())
                && !declared.contains(cu.getMinAddress().getOffset())
                && rebasedTargets.add(cu.getMinAddress().getOffset())) {
                long base = cu.getMinAddress().getOffset();
                headRebase.put(e.getOffset(), base);
                List<Instruction> head = new ArrayList<>();
                head.add((Instruction) cu);
                heads.put(base, head);
                n++;
                filledInsns += head.size();
                println(String.format("body head: 0x%x re-based on the entry 0x%x inside it (%s)",
                                      e.getOffset(), base, cu));
                continue;
            }
            if (cu != null) {
                listing.clearCodeUnits(cu.getMinAddress(), cu.getMaxAddress(), false);
                clearedBlockers++;
            }
            long stopAt;
            {
                List<Instruction> bodyInsns = instructionsOf(f.getBody());
                stopAt = bodyInsns.isEmpty() ? e.getOffset() + 64
                                             : bodyInsns.get(0).getAddress().getOffset();
            }
            List<Instruction> head = new ArrayList<>();
            Address cur = e;
            for (int rounds = 0; rounds < 32 && cur.getOffset() < stopAt; rounds++) {
                /* the same treatment extraEntries gives an address the program ran: clear
                 * the window and decode it, so a unit that straddles the entry (0x47151 is
                 * inside the instruction the analysis decoded from before the entry) goes
                 * and the boundary is the program's */
                listing.clearCodeUnits(cur, cur.add(31), false);
                decodeWindow(cur, cur.add(31), b);
                Instruction i = listing.getInstructionAt(cur);
                if (i == null) break;                 /* a data byte: no instruction here */
                head.add(i);
                cur = i.getMaxAddress().add(1);
            }
            if (head.isEmpty()) {
                println(String.format("body head: 0x%x did not decode", e.getOffset()));
                continue;
            }
            heads.put(e.getOffset(), head);
            n++;
            filledInsns += head.size();
            println(String.format("body head: 0x%x decoded %d instruction(s), first %s",
                                  e.getOffset(), head.size(), head.get(0)));
        }
        return n;
    }

    /* Linear-decode the bytes of [t, end) until none of them is undefined.  One
     * DisassembleCommand stops *at* a control transfer, so a window that starts at a
     * function head needs several: decoding from 0x136A7 restored the 12-byte thunk and
     * left the function it calls (0x136B8 `PUSHAD`) without instructions.  A byte that is
     * undefined and still refuses to decode is inside a stale unit - drop that unit and
     * ask again (bounded); if nothing contains it, the byte is really data. */
    void decodeWindow(Address t, Address end, MemoryBlock tb) {
        var listing = currentProgram.getListing();
        Address cur = t;
        for (int rounds = 0; rounds < 64; rounds++) {
            boolean ok = new DisassembleCommand(cur, new AddressSet(t, tb.getEnd()), false)
                             .applyTo(currentProgram, monitor);
            Address hole = null;
            for (Address p = t; p.compareTo(end) < 0; p = p.add(1)) {
                if (listing.isUndefined(p, p)) { hole = p; break; }
            }
            if (hole == null) break;
            if (hole.equals(cur) && !ok) {
                CodeUnit cont = listing.getCodeUnitContaining(hole);
                if (cont != null) {
                    listing.clearCodeUnits(cont.getMinAddress(), cont.getMaxAddress(), false);
                    clearedBlockers++;
                    continue;
                }
                break;
            }
            cur = hole;
        }
    }

    /* Instructions that the listing decodes but no function body contains.  They are not
     * decoration: the guest reaches some of them through *computed* calls, which no static
     * sweep can see - the switch of FUN_0005BB6E is a table of 3-byte JMP entries at
     * 0x5BBD9 + 3*i, and the entry at 0x5BBE2 is called directly while its neighbours were
     * recovered as functions.  Emitting them keeps the translation total over the code
     * units, so a call into any decoded instruction has something to enter.
     *
     * A run ends at an instruction that cannot fall through (RET/JMP/HLT), which also makes
     * each jump-table entry its own small body. */
    List<Body> orphanBodies(ghidra.program.model.address.AddressSetView covered) {
        List<Body> out = new ArrayList<>();
        List<Instruction> run = new ArrayList<>();
        long bytes = 0;
        for (Instruction i : currentProgram.getListing().getInstructions(true)) {
            if (covered.contains(i.getAddress())) {
                if (!run.isEmpty()) { out.add(newOrphan(run, bytes)); run = new ArrayList<>(); bytes = 0; }
                continue;
            }
            run.add(i);
            bytes += i.getLength();
            orphanInsns++;
            String m = i.getMnemonicString().toUpperCase();
            if (m.startsWith("RET") || m.startsWith("IRET") || m.startsWith("JMPF")
                || m.equals("JMP") || m.equals("HLT")) {
                out.add(newOrphan(run, bytes));
                run = new ArrayList<>();
                bytes = 0;
            }
        }
        if (!run.isEmpty()) out.add(newOrphan(run, bytes));
        return out;
    }

    Body newOrphan(List<Instruction> run, long bytes) {
        long e = run.get(0).getAddress().getOffset();
        return new Body(e, String.format("ORPHAN at 0x%08x", e), bytes, new ArrayList<>(run));
    }

    // =========================================================================
    String emitFunction(Function f) {
        return emitBody(new Body(f.getEntryPoint().getOffset(), f.getName(),
                                 f.getBody().getNumAddresses(), instructionsOf(f.getBody())));
    }

    // =========================================================================
    String emitBody(Body body) {
        functionEntry = body.entry;
        currentFunctionName = String.format("fn_%08x", functionEntry);
        uniqueVars.clear();
        branchTargets.clear();
        labels.clear();
        loopHeads.clear();
        funcAddrs.clear();

        List<Instruction> insns = body.insns;

        StringBuilder sb = new StringBuilder();
        if (insns.isEmpty()) {
            sb.append(String.format("// %s  (0x%08x, 0 bytes) - no instructions\n", body.name, functionEntry));
            sb.append(String.format("void fn_%08x(void)\n{\n  ENTRY(0x%08x);\n  bad_call(0x%08x);\n}\n\n",
                functionEntry, functionEntry, functionEntry));
            return sb.toString();
        }
        functionEnd = insns.get(insns.size() - 1).getMaxAddress().getOffset() + 1;
        for (Instruction i : insns) funcAddrs.add(i.getAddress().getOffset());

        // pass 1: unique temporaries, branch targets, loop heads
        for (Instruction i : insns)
            for (PcodeOp op : i.getPcode()) collectOp(op);
        /* A REP instruction's charge needs the element count it actually consumed, so the
         * count in ECX is kept in a temporary of its own (declared with the other temps,
         * which is why this pass registers it before the declarations are written). */
        for (Instruction i : insns)
            if (repElementSize(i) > 0) uniqueVars.merge(repTemp(i), 4, Math::max);
        for (long a : funcAddrs) if (a != functionEntry) branchTargets.add(a);
        labels.addAll(branchTargets);
        // a backward branch to the function's own entry is a loop, so the entry needs a
        // label too (it is not a g_entry case: call_near() calls the function directly)
        boolean entryIsTarget = false;
        for (Instruction i : insns)
            for (PcodeOp op : i.getPcode())
                if ((op.getOpcode() == PcodeOp.BRANCH || op.getOpcode() == PcodeOp.CBRANCH)
                    && op.getInput(0).getOffset() == functionEntry) entryIsTarget = true;
        if (entryIsTarget) labels.add(functionEntry);
        for (Instruction i : insns)
            for (PcodeOp op : i.getPcode())
                if (op.getOpcode() == PcodeOp.BRANCH || op.getOpcode() == PcodeOp.CBRANCH) {
                    long t = op.getInput(0).getOffset();
                    // a backward branch (or a branch to itself, the classic delay loop) is
                    // where guest time is allowed to pass
                    if (t <= i.getAddress().getOffset() && funcAddrs.contains(t)
                        && !isRepString(i)) loopHeads.add(t);
                }

        sb.append(String.format("// %s  (0x%08x, %d bytes, %d instructions)\n", body.name, functionEntry,
            body.bytes, insns.size()));
        sb.append("void ").append(currentFunctionName).append("(void)\n{\n");
        sb.append(String.format("  ENTRY(0x%08x);\n", functionEntry));
        // Every temporary starts at 0.  A temp the p-code reads before writing it would
        // otherwise be whatever was on the host stack, which is not a machine state: the
        // only place this happens is an instruction decoded out of data (the orphan code
        // contains an `ANDPS XMM4,[ECX+0x62]`, whose 16-byte LOAD is wider than
        // mem_read_n provides), and 0 keeps that deterministic.
        for (var e : uniqueVars.entrySet())
            sb.append("  ").append(ctype(e.getValue())).append(' ').append(e.getKey()).append(" = 0;\n");

        // A call or jump may enter anywhere in the body: keep a label and a g_entry
        // case for every instruction so call_near() can re-enter it.
        sb.append("  if (g_entry) {\n    switch (g_entry) {\n");
        for (long t : branchTargets)
            sb.append(String.format("      case 0x%08xu: g_entry = 0; goto L_%08x;\n", t, t));
        sb.append("      default: bad_entry(g_entry); g_entry = 0; break;\n    }\n  }\n");

        for (Instruction i : insns) {
            long ia = i.getAddress().getOffset();
            if (labels.contains(ia)) {
                // the null statement keeps the label legal when the instruction it names
                // emits no C at all (a NOP, or a byte the hole fill decoded as one)
                sb.append(String.format("L_%08x: ;\n", ia));
                // The machine delivers an interrupt at this point, and the interrupt frame
                // it pushes carries the address the machine was at: without this the pushed
                // IP was whatever an earlier module run in the interpreter had left in the
                // pc hint (measured: a 12-byte frame on the guest stack held 0x25a23 where
                // the same frame held 0x2c5a2 in the oracle - both are poll sites, and the
                // oracle pushes the address it is standing on).
                if (loopHeads.contains(ia))
                    sb.append(String.format("  guest_pc(0x%08xu); host_poll();\n", ia));
            }
            insnCount++;
            int repSize = repElementSize(i);
            if (repSize > 0) {
                /* A REP string instruction is one instruction on the CPU: its element loop
                 * is p-code, not guest branches, so no poll belongs inside it (a poll per
                 * byte made a 64 KiB blit cost 64 ms of guest time - seven retraces - and
                 * the guest's frame clock read 10 fps where its own logic assumes far less).
                 * What it does cost is hardware time, charged at the rate in runtime32.c -
                 * for the elements it actually consumed, because `repne scasb` with a count
                 * of 0xffffffff is how the runtime measures a string and it must not be
                 * charged for 4 G elements.  The charge has to run on the loop's *exit*
                 * path, not after it: the exit is a goto to the next instruction's label,
                 * so that goto is redirected to a local epilogue label first.
                 *
                 * The element count is captured once, *before* the loop: Ghidra's loop
                 * branches back to the instruction's own label, so a capture at that label
                 * would be re-executed every iteration and the charge would only cover the
                 * last one (a 4-byte `rep movsb` then charged nothing at all - the oracle's
                 * REP trace showed `0 element(s)` for every copy that ran to completion).
                 * The loop therefore branches to `_reploop`, after the capture. */
                repStringOps++;
                long at = i.getAddress().getOffset();
                String done = String.format("L_%08x_repdone", at);
                String loop = String.format("L_%08x_reploop", at);
                sb.append(String.format("  %s = R32(0x4);\n", repTemp(i)));
                sb.append(loop).append(": ;\n");
                int opsStart = sb.length();
                emitInstruction(i, sb);
                String ops = sb.substring(opsStart)
                               .replace("goto L_" + String.format("%08x", at) + ";",
                                        "goto " + loop + ";")
                               .replace("goto L_" + String.format("%08x", at + i.getLength()) + ";",
                                        "goto " + done + ";");
                sb.setLength(opsStart);
                sb.append(ops);
                sb.append(done).append(": ;\n");
                sb.append(String.format("  guest_pc(0x%08xu);\n", at));
                sb.append(String.format("  host_rep_charge(%s - R32(0x4), %d);\n", repTemp(i), repSize));
                continue;
            }
            emitInstruction(i, sb);
        }
        String lastM = insns.get(insns.size() - 1).getMnemonicString().toUpperCase();
        boolean lastTerminates = lastM.startsWith("RET") || lastM.startsWith("IRET")
            || lastM.equals("JMP") || lastM.equals("JMPF") || lastM.equals("HLT");
        // A body that runs off its end continues in the next function (shared tails):
        // call the successor, which returns through the RET that pops our caller's frame.
        if (!lastTerminates) {
            if (functionEntries.contains(functionEnd)) {
                sb.append(String.format("  call_near(0x%08xu);\n", functionEnd));
                fallThroughs++;
            }
            else if (currentProgram.getListing().getInstructionAt(toAddr(functionEnd)) != null) {
                // the analysis cut this body short where the original kept going: transfer
                // to the next instruction instead of returning silently
                sb.append(String.format("  /* body cut short at 0x%08x - continue there */\n", functionEnd));
                sb.append(String.format("  g_tail = 0x%08xu;\n  return;\n", functionEnd));
                cutShort++;
            }
            else {
                sb.append(String.format("  /* falls off the end at 0x%08x without a function to continue in */\n", functionEnd));
                if (body.name.startsWith("ORPHAN at 0x")) cutShortDeadOrphan++;
                /* A hole the emitter could not fill is only a real defect when the program walks
                 * into it, and a run names every one it reaches: this is a host-side report (no
                 * guest state is touched), printed once per address by runtime32.c. */
                sb.append(String.format("  host_fell_off(0x%08xu);\n", functionEnd));
                cutShortDead++;
                println(String.format("EmitC32: fn_%08x ends at 0x%08x without control flow and is not"
                    + " followed by a function (body cut short - see the entry list)", functionEntry, functionEnd));
            }
        }
        sb.append("}\n\n");
        return sb.toString();
    }

    void collectOp(PcodeOp op) {
        Varnode out = op.getOutput();
        if (out != null && isUnique(out)) addUnique(out);
        for (Varnode in : op.getInputs())
            if (isUnique(in)) addUnique(in);
    }

    void addUnique(Varnode v) {
        uniqueVars.merge(uniqueName(v), v.getSize(), Math::max);
    }

    static String uniqueName(Varnode v) { return "u" + Long.toHexString(v.getOffset()); }

    /* The instructions of a function body, walking *every* address range it has and
     * stepping over bytes the listing left undefined.  getInstructions(body, true)
     * iterates forward and stops at the first address that is not an instruction, so a
     * body the analysis left with a hole was emitted only up to that hole: FUN_0005BB6E
     * (222 bytes) came out as 4 instructions, its remaining fragments as separate
     * functions with overlapping ranges, and a CALL into the hole (0x5BBE2) found no
     * translated instruction at all. */
    List<Instruction> instructionsOf(ghidra.program.model.address.AddressSetView body) {
        List<Instruction> out = new ArrayList<>();
        var listing = currentProgram.getListing();
        for (ghidra.program.model.address.AddressRange r : body.getAddressRanges()) {
            ghidra.program.model.address.Address a = r.getMinAddress();
            while (a != null && a.compareTo(r.getMaxAddress()) <= 0) {
                Instruction i = listing.getInstructionAt(a);
                if (i == null) { a = a.add(1); continue; }   /* undefined byte: step over it */
                out.add(i);
                a = i.getMaxAddress().add(1);
            }
        }
        return out;
    }

    // =========================================================================
    // instructions
    // =========================================================================
    void emitInstruction(Instruction insn, StringBuilder sb) {
        String m = insn.getMnemonicString().toUpperCase();
        relBranch.clear();
        if (m.length() > 1 && m.charAt(0) == 'F') x87Insns++;

        if (m.equals("CLI")) sb.append("  g_iflag = 0;\n");
        else if (m.equals("STI")) sb.append("  g_iflag = 1;\n");

        if (m.equals("INT") || m.equals("INT3") || m.equals("INT1") || m.equals("INTO")) {
            emitInt(insn, m, sb);
            return;
        }
        if (m.startsWith("RET") || m.startsWith("IRET")) {
            // The RET p-code pops the return address (LOAD EIP, ESP += 4) and the Watcom
            // callee-pop of stack arguments (ESP += n); only the address is discarded.
            // An IRETD also pops EFLAGS, and the condition codes have to follow it.
            for (PcodeOp op : insn.getPcode()) {
                if (op.getOpcode() == PcodeOp.RETURN) continue;
                int before = sb.length();
                emitOp(op, sb);
                if (sb.substring(before).contains("R32(0x280) =")) {
                    sb.append("  set_guest_flags(R32(0x280));\n");
                    eflagsFills++;
                }
            }
            sb.append("  return;\n");
            return;
        }
        if (m.startsWith("CALLF")) { emitFarCall(insn, sb); return; }
        if (m.startsWith("JMPF"))  { emitFarJump(insn, sb); return; }

        String auxM = m;
        int aux = auxCarryKind(auxM);
        // getPcode() builds a fresh array of op objects on every call, so the same array
        // has to be searched and emitted - comparing an op from one array with an op from
        // another never matches and silently dropped every AF computation.
        PcodeOp[] ops = insn.getPcode();
        PcodeOp auxAt = null;
        if (aux != AUX_NONE) {
            auxAt = auxCarryAnchor(ops, aux);
            if (auxAt == null) auxMissing++;
        }
        // Labels this instruction's own p-code branches to (see relBranch): collect them
        // first, because a backward one has to be labelled before the ops are emitted.
        relBranchInsn = insn.getAddress().getOffset();
        Set<Integer> relLabels = new TreeSet<>();
        for (int k = 0; k < ops.length; k++) {
            int oc = ops[k].getOpcode();
            if (oc != PcodeOp.BRANCH && oc != PcodeOp.CBRANCH) continue;
            if (!ops[k].getInput(0).isConstant()) continue;
            long t = k + (int) ops[k].getInput(0).getOffset();
            if (t < 0 || t > ops.length) {
                println(String.format("EmitC32: 0x%08x branches to p-code op %d of %d - not a"
                    + " label inside the instruction", relBranchInsn, t, ops.length));
                continue;
            }
            relBranch.put(ops[k], t);
            relLabels.add((int) t);
        }
        if (!relLabels.isEmpty()) relBranchInsns++;
        for (int k = 0; k < ops.length; k++) {
            if (relLabels.contains(k)) sb.append(String.format("L_%08x_%d:\n", relBranchInsn, k));
            if (ops[k] == auxAt) emitAuxCarry(aux, ops[k], sb);
            int before = sb.length();
            emitOp(ops[k], sb);
            /* A write to the EFLAGS *dword* - POPFD and IRETD are the two in this program -
             * must also reach the condition-code bytes the emitted code reads
             * (R8(0x200..0x20b)); Ghidra models EFLAGS as one register and never
             * decomposes it.  The machine's delivery path restored them from its own
             * snapshot, so the whole run agreed anyway, but a replayed handler showed the
             * difference (fn_000289D7: pf/zf/af of the handler's last arithmetic instead
             * of the frame's).  The test is on the emitted text because Ghidra writes the
             * register from a temporary in several different p-code shapes. */
            String added = sb.substring(before);
            if (added.contains("R32(0x280) =") && !added.contains("set_guest_flags")) {
                sb.append("  set_guest_flags(R32(0x280));\n");
                eflagsFills++;
            }
        }
        if (relLabels.contains(ops.length))
            sb.append(String.format("L_%08x_%d: ;\n", relBranchInsn, ops.length));

        /* `PUSH <segment>` is a four-byte store on the stack, but Ghidra's p-code stores
         * only the two bytes of the selector - the upper half of the slot then keeps
         * whatever the stack held there.  The CPU zero-extends the selector into the
         * 32-bit slot, and the difference is machine state: it shows up in the stack the
         * state hash covers (the oracle found it as a `PUSH FS`/`PUSH ES` pair that left
         * 0x06 and 0x2c where the original machine has 0).  The push width is the amount
         * the p-code subtracts from ESP, so the operand-size prefix decides it. */
        if (m.equals("PUSH")) {
            Object[] objs = insn.getOpObjects(0);
            boolean seg = false;
            if (objs.length == 1 && objs[0] instanceof Register) {
                String rn = ((Register) objs[0]).getName().toUpperCase();
                seg = rn.equals("ES") || rn.equals("CS") || rn.equals("SS")
                   || rn.equals("DS") || rn.equals("FS") || rn.equals("GS");
            }
            if (seg) {
                int width = 0;
                for (PcodeOp op : ops)
                    if (op.getOpcode() == PcodeOp.INT_SUB && op.getOutput() != null
                        && op.getOutput().isRegister() && op.getOutput().getOffset() == 0x10
                        && op.getInput(1).isConstant())
                        width = (int) op.getInput(1).getOffset();
                if (width == 4) {
                    sb.append("  MEMW16((uint32_t)(R32(0x10) + 0x2u), 0u);\n");
                    pushSegFills++;
                }
            }
        }
    }

    void emitInt(Instruction insn, String m, StringBuilder sb) {
        int vector;
        if (m.equals("INT")) {
            Scalar s = (Scalar) insn.getOpObjects(0)[0];
            vector = (int) s.getUnsignedValue();
        }
        else if (m.equals("INT3")) vector = 3;
        else if (m.equals("INT1")) vector = 1;
        else vector = 4;
        intSites++;
        intVectors[vector & 0xff]++;
        // Any p-code other than the swi/CALLIND pair is part of the instruction's own
        // argument setup and stays.
        for (PcodeOp op : insn.getPcode()) {
            int oc = op.getOpcode();
            if (oc == PcodeOp.CALLIND) continue;
            if (oc == PcodeOp.CALLOTHER
                && "swi".equals(currentProgram.getLanguage().getUserDefinedOpName((int) op.getInput(0).getOffset())))
                continue;
            emitOp(op, sb);
        }
        sb.append(String.format("  dos_int(0x%02x);\n", vector));
    }

    /* The REP-prefixed string instructions.  Ghidra lifts each one as a loop *inside* a
     * single instruction, so the element loop is p-code: the original has no guest branch
     * there and takes no interrupt inside it.  The emitter therefore keeps the loop for
     * exactness but charges its hardware time in one go (host_rep_charge), instead of a
     * poll per element - a 64 KiB `rep movsb` blit cost 64 ms of guest time that way, the
     * guest measured its own frame at seven retraces and its 100 ms fade loop never
     * terminated (0x4719c on the vehicle screen).  The mnemonic Ghidra reports for these
     * is `MOVSB.REP`, `STOSD.REP`, `CMPSW.REPE`, ... */
    boolean isRepString(Instruction insn) {
        return repElementSize(insn) > 0;
    }

    /* the element width of a REP string instruction, or 0 when the instruction is not one */
    int repElementSize(Instruction insn) {
        String m = insn.getMnemonicString().toUpperCase();
        if (!m.contains(".REP")) return 0;
        if (m.endsWith("SB.REP") || m.endsWith("SB.REPE") || m.endsWith("SB.REPNE")) return 1;
        if (m.endsWith("SW.REP") || m.endsWith("SW.REPE") || m.endsWith("SW.REPNE")) return 2;
        if (m.endsWith("SD.REP") || m.endsWith("SD.REPE") || m.endsWith("SD.REPNE")) return 4;
        return 1;
    }

    /* the temporary that holds a REP instruction's starting element count */
    static String repTemp(Instruction insn) {
        return "urep" + Long.toHexString(insn.getAddress().getOffset());
    }

    /* A far call pushes CS and then the return offset, and the callee's RETF pops both.
     * Ghidra stores only the two bytes of the selector, so the upper half of that slot
     * keeps whatever the stack held there while the CPU zero-extends it - the same
     * difference `PUSH <segment>` had (see the fill in emitInstruction).  Measured: the
     * frame of `CALLF [EBP+0x8]` at 0x65036 left 0x06 where the oracle has 0, and the
     * per-function diff named it (ram 0007a576 00 != 06) in four driver wrappers. */
    static boolean isSegmentPushStore(PcodeOp op) {
        if (op.getOpcode() != PcodeOp.STORE) return false;
        Varnode val = op.getInput(2);
        if (val == null || !val.isRegister() || val.getSize() != 2) return false;
        long off = val.getOffset();
        boolean seg = off == 0x100 || off == 0x102 || off == 0x104 || off == 0x106
                   || off == 0x108 || off == 0x10a;
        if (!seg) return false;
        Varnode addr = op.getInput(1);
        return addr != null && addr.isRegister() && addr.getOffset() == 0x10;
    }

    void emitFarCall(Instruction insn, StringBuilder sb) {
        farCalls++;
        Varnode target = null;
        for (PcodeOp op : insn.getPcode()) {
            int oc = op.getOpcode();
            if (oc == PcodeOp.CALLIND) { target = op.getInput(0); continue; }
            if (oc == PcodeOp.CALL || oc == PcodeOp.BRANCH || oc == PcodeOp.CBRANCH
                || oc == PcodeOp.RETURN) continue;
            boolean segPush = isSegmentPushStore(op);
            emitOp(op, sb);
            if (segPush) {
                sb.append("  MEMW16((uint32_t)(R32(0x10) + 0x2u), 0u);\n");
                pushSegFills++;
            }
        }
        // DOS/4GW far call: the 48-bit pointer sits at the address the CALLIND names; the
        // CS:retaddr push above is what the callee's RETF pops.
        sb.append("  call_far((uint32_t)(")
          .append(target == null ? "0" : expr(target, target.getSize())).append("));\n");
    }

    /* A far jump is a transfer through a 48-bit pointer whose bytes are part of the
     * instruction - and the program patches them.  The SOS timer handler saves the
     * vector it found with INT 31h 0204h / INT 21h 3508h, then overwrites the operand of
     * its own `JMPF 0000:00000000` (0x28ADA the offset, 0x28ADE the selector) with it,
     * so the CPU fetches the chain target when the jump executes.  Ghidra decoded the
     * image's bytes and lifted the branch to the constant they hold, which turned the
     * chain into a jump to 0: the handler "returned" without the IRET that gives the
     * interrupt frame back, and every tick leaked twelve bytes of guest stack.  So the
     * pointer is read from the same bytes the CPU reads, and the target is the
     * selector's base plus the offset (base 0 for the program's own flat selectors). */
    void emitFarJump(Instruction insn, StringBuilder sb) {
        farJumps++;
        byte[] bytes;
        try { bytes = insn.getBytes(); } catch (MemoryAccessException e) { bytes = new byte[0]; }
        long at = insn.getAddress().getOffset();
        if (bytes.length == 7 && (bytes[0] & 0xff) == 0xea) {   /* JMP FAR ptr16:32 */
            sb.append(String.format("  R16(0x102) = (uint16_t)(MEM16(0x%08xu));\n", at + 5));
            sb.append(String.format("  g_tail = (uint32_t)(seg_base(R16(0x102)) + MEM32(0x%08xu));\n",
                                    at + 1));
            sb.append("  return;\n");
            return;
        }
        boolean csLoaded = false;
        for (PcodeOp op : insn.getPcode()) {                    /* JMPF [mem] / [reg] */
            int oc = op.getOpcode();
            if (oc == PcodeOp.BRANCHIND) {
                Varnode t = op.getInput(0);
                /* the selector only contributes when this instruction loaded one: a
                 * `JMPF [reg]` lifts to the offset alone, and CS is then not ours to add */
                sb.append(csLoaded ? "  g_tail = (uint32_t)(seg_base(R16(0x102)) + ("
                                   : "  g_tail = (uint32_t)(")
                  .append(expr(t, t.getSize())).append(");\n  return;\n");
                continue;
            }
            if (oc == PcodeOp.BRANCH) continue;
            if (op.getOutput() != null && op.getOutput().isRegister()
                && op.getOutput().getOffset() == 0x102) csLoaded = true;
            emitOp(op, sb);
        }
    }

    // =========================================================================
    // p-code ops
    // =========================================================================
    void emitOp(PcodeOp op, StringBuilder sb) {
        opCount++;
        int oc = op.getOpcode();
        int osz = op.getOutput() == null ? 0 : op.getOutput().getSize();
        switch (oc) {
            case PcodeOp.COPY: {
                Varnode in = op.getInput(0);
                store(op.getOutput(), expr(in, osz), sb);
                return;
            }
            case PcodeOp.LOAD: {
                Varnode addr = op.getInput(1);
                store(op.getOutput(), memReadExpr(osz, addressExpr(addr)), sb);
                return;
            }
            case PcodeOp.STORE: {
                Varnode addr = op.getInput(1), val = op.getInput(2);
                sb.append("  ").append(memWriteStmt(val.getSize(), addressExpr(addr),
                    expr(val, val.getSize()))).append('\n');
                return;
            }
            case PcodeOp.BRANCH:
            case PcodeOp.CBRANCH: {
                Long rel = relBranch.get(op);
                if (rel != null) {                  /* a SLEIGH label inside this instruction */
                    if (oc == PcodeOp.CBRANCH)
                        sb.append("  if (").append(condExpr(op.getInput(1)))
                          .append(String.format(") goto L_%08x_%d;\n", relBranchInsn, rel));
                    else
                        sb.append(String.format("  goto L_%08x_%d;\n", relBranchInsn, rel));
                    return;
                }
                long t = op.getInput(0).getOffset();
                if (funcAddrs.contains(t)) {
                    if (oc == PcodeOp.CBRANCH)
                        sb.append("  if (").append(condExpr(op.getInput(1))).append(String.format(") goto L_%08x;\n", t));
                    else
                        sb.append(String.format("  goto L_%08x;\n", t));
                }
                else if (oc == PcodeOp.CBRANCH) {
                    // conditional tail transfer: on false the body continues normally
                    sb.append("  if (").append(condExpr(op.getInput(1)))
                      .append(String.format(") { g_tail = 0x%08xu; return; }\n", t));
                }
                else {
                    sb.append(String.format("  g_tail = 0x%08xu;\n  return;\n", t));
                }
                return;
            }
            case PcodeOp.CALL: {
                // always through call_near: the callee may tail-jump, and call_near()
                // resolves that chain before we continue with the next instruction
                long t = op.getInput(0).getOffset();
                sb.append(String.format("  call_near(0x%08xu);\n", t));
                return;
            }
            case PcodeOp.CALLIND: {
                indirectCalls++;
                Varnode t = op.getInput(0);
                sb.append("  call_near((uint32_t)(").append(expr(t, t.getSize())).append("));\n");
                return;
            }
            case PcodeOp.BRANCHIND: {
                computedJumps++;
                Varnode t = op.getInput(0);
                sb.append("  g_tail = (uint32_t)(").append(expr(t, t.getSize())).append(");\n  return;\n");
                return;
            }
            case PcodeOp.RETURN:
                sb.append("  return;\n");
                return;
            case PcodeOp.CALLOTHER:
                emitCallOther(op, sb);
                return;
            case PcodeOp.INT_ADD:
                store(op.getOutput(), expr(op.getInput(0), osz) + " + " + expr(op.getInput(1), osz), sb);
                return;
            case PcodeOp.INT_SUB:
                store(op.getOutput(), expr(op.getInput(0), osz) + " - " + expr(op.getInput(1), osz), sb);
                return;
            case PcodeOp.INT_AND:
                store(op.getOutput(), expr(op.getInput(0), osz) + " & " + expr(op.getInput(1), osz), sb);
                return;
            case PcodeOp.INT_OR:
                store(op.getOutput(), expr(op.getInput(0), osz) + " | " + expr(op.getInput(1), osz), sb);
                return;
            case PcodeOp.INT_XOR:
                store(op.getOutput(), expr(op.getInput(0), osz) + " ^ " + expr(op.getInput(1), osz), sb);
                return;
            case PcodeOp.INT_MULT: {
                /* A multiply has to be widened *signedly*: the p-code for `IMUL r/m16`
                 * extends both operands to four bytes first, so a negative operand is
                 * 0xFFFFFFFF - and widening that with (uint64_t) turns -1 into
                 * 4294967295, which corrupts the high half of every signed product while
                 * the low half stays right.  `(int64_t)(int32_t)` reads the same bytes as
                 * the two's-complement value they denote, so it is also correct for a
                 * zero-extended operand (an unsigned MUL's 0x0000FFFF stays 65535).  At
                 * eight bytes the low 64 bits of a signed and an unsigned product are the
                 * same, so that width keeps the unsigned form. */
                if (osz >= 8) {
                    store(op.getOutput(), "(uint64_t)(" + expr(op.getInput(0), osz) + ") * (uint64_t)("
                        + expr(op.getInput(1), osz) + ")", sb);
                } else {
                    String t = stype(osz);
                    store(op.getOutput(), "(int64_t)(" + t + ")(" + expr(op.getInput(0), osz)
                        + ") * (int64_t)(" + t + ")(" + expr(op.getInput(1), osz) + ")", sb);
                }
                return;
            }
            case PcodeOp.INT_DIV:
                store(op.getOutput(), divCall("udiv", osz, op.getInput(0), op.getInput(1)), sb);
                return;
            case PcodeOp.INT_SDIV:
                store(op.getOutput(), divCall("sdiv", osz, op.getInput(0), op.getInput(1)), sb);
                return;
            case PcodeOp.INT_REM:
                store(op.getOutput(), divCall("urem", osz, op.getInput(0), op.getInput(1)), sb);
                return;
            case PcodeOp.INT_SREM:
                store(op.getOutput(), divCall("srem", osz, op.getInput(0), op.getInput(1)), sb);
                return;
            case PcodeOp.INT_LEFT:
                store(op.getOutput(), "(uint64_t)(" + expr(op.getInput(0), osz) + ") << ("
                    + expr(op.getInput(1), op.getInput(1).getSize()) + ")", sb);
                return;
            case PcodeOp.INT_RIGHT:
                store(op.getOutput(), expr(op.getInput(0), osz) + " >> ("
                    + expr(op.getInput(1), op.getInput(1).getSize()) + ")", sb);
                return;
            case PcodeOp.INT_SRIGHT:
                store(op.getOutput(), "(" + stype(osz) + ")(" + expr(op.getInput(0), osz) + ") >> ("
                    + expr(op.getInput(1), op.getInput(1).getSize()) + ")", sb);
                return;
            case PcodeOp.INT_NEGATE:
                store(op.getOutput(), "~" + expr(op.getInput(0), osz), sb);
                return;
            case PcodeOp.INT_2COMP:
                store(op.getOutput(), "(" + ctype(osz) + ")0 - " + expr(op.getInput(0), osz), sb);
                return;
            case PcodeOp.INT_ZEXT:
                store(op.getOutput(), expr(op.getInput(0), op.getInput(0).getSize()), sb);
                return;
            case PcodeOp.INT_SEXT:
                store(op.getOutput(), "(" + stype(op.getInput(0).getSize()) + ")("
                    + expr(op.getInput(0), op.getInput(0).getSize()) + ")", sb);
                return;
            case PcodeOp.INT_EQUAL:
            case PcodeOp.INT_NOTEQUAL:
            case PcodeOp.INT_LESS:
            case PcodeOp.INT_LESSEQUAL:
            case PcodeOp.INT_SLESS:
            case PcodeOp.INT_SLESSEQUAL: {
                int sz = Math.max(op.getInput(0).getSize(), op.getInput(1).getSize());
                boolean signed = oc == PcodeOp.INT_SLESS || oc == PcodeOp.INT_SLESSEQUAL;
                String a = signed ? "(" + stype(sz) + ")(" + expr(op.getInput(0), sz) + ")"
                                  : expr(op.getInput(0), sz);
                String b = signed ? "(" + stype(sz) + ")(" + expr(op.getInput(1), sz) + ")"
                                  : expr(op.getInput(1), sz);
                String sgn;
                switch (oc) {
                    case PcodeOp.INT_EQUAL: sgn = "=="; break;
                    case PcodeOp.INT_NOTEQUAL: sgn = "!="; break;
                    case PcodeOp.INT_LESS: case PcodeOp.INT_SLESS: sgn = "<"; break;
                    default: sgn = "<="; break;
                }
                store(op.getOutput(), "(" + a + " " + sgn + " " + b + ")", sb);
                return;
            }
            case PcodeOp.BOOL_NEGATE:
                store(op.getOutput(), "!(" + condExpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.BOOL_AND:
                store(op.getOutput(), "(" + condExpr(op.getInput(0)) + " && " + condExpr(op.getInput(1)) + ")", sb);
                return;
            case PcodeOp.BOOL_OR:
                store(op.getOutput(), "(" + condExpr(op.getInput(0)) + " || " + condExpr(op.getInput(1)) + ")", sb);
                return;
            case PcodeOp.BOOL_XOR:
                store(op.getOutput(), "(" + condExpr(op.getInput(0)) + " != " + condExpr(op.getInput(1)) + ")", sb);
                return;
            case PcodeOp.POPCOUNT:
                store(op.getOutput(), "guest_popcount((uint32_t)("
                    + expr(op.getInput(0), op.getInput(0).getSize()) + "))", sb);
                return;
            case PcodeOp.SUBPIECE: {
                int sz = op.getInput(0).getSize();
                long shift = op.getInput(1).getOffset() * 8;
                store(op.getOutput(), "((uint64_t)(" + expr(op.getInput(0), sz) + ") >> " + shift + ")", sb);
                return;
            }
            case PcodeOp.INT_CARRY: {
                int sz = op.getInput(0).getSize();
                String max = sz >= 8 ? "0xffffffffffffffffULL" : String.format("0x%xULL", (1L << (sz * 8)) - 1);
                store(op.getOutput(), "(((uint64_t)(" + expr(op.getInput(0), sz) + ") + (uint64_t)("
                    + expr(op.getInput(1), sz) + ")) > " + max + ")", sb);
                return;
            }
            case PcodeOp.INT_SCARRY:
            case PcodeOp.INT_SBORROW: {
                // the wide result is compared with its own truncation, so the temporary
                // never overflows in type t (which would be undefined behaviour)
                int sz = op.getInput(0).getSize();
                String wide = sz <= 1 ? "int16_t" : sz <= 2 ? "int32_t" : "int64_t";
                String t = stype(sz);
                String sign = oc == PcodeOp.INT_SCARRY ? " + " : " - ";
                String out = lvalue(op.getOutput());
                if (isRam(op.getOutput())) {
                    // widened temporaries are never written straight to memory by Ghidra,
                    // but keep the expression valid if one is
                    store(op.getOutput(), "(" + t + ")((" + wide + ")(" + t + ")("
                        + expr(op.getInput(0), sz) + ")" + sign + "(" + wide + ")(" + t + ")("
                        + expr(op.getInput(1), sz) + "))", sb);
                    return;
                }
                sb.append("  { ").append(wide).append(" w = (").append(wide).append(")(").append(t).append(")(")
                  .append(expr(op.getInput(0), sz)).append(")").append(sign).append("(").append(wide)
                  .append(")(").append(t).append(")(").append(expr(op.getInput(1), sz)).append("); ")
                  .append(out).append(" = (").append(ctype(sz)).append(")(w != (").append(t).append(")w); }\n");
                return;
            }
            /* ---- x87 ---- */
            case PcodeOp.FLOAT_ADD:
                store(op.getOutput(), "(" + fexpr(op.getInput(0)) + " + " + fexpr(op.getInput(1)) + ")", sb);
                return;
            case PcodeOp.FLOAT_SUB:
                store(op.getOutput(), "(" + fexpr(op.getInput(0)) + " - " + fexpr(op.getInput(1)) + ")", sb);
                return;
            case PcodeOp.FLOAT_MULT:
                store(op.getOutput(), "(" + fexpr(op.getInput(0)) + " * " + fexpr(op.getInput(1)) + ")", sb);
                return;
            case PcodeOp.FLOAT_DIV:
                store(op.getOutput(), "(" + fexpr(op.getInput(0)) + " / " + fexpr(op.getInput(1)) + ")", sb);
                return;
            case PcodeOp.FLOAT_NEG:
                store(op.getOutput(), "(-" + fexpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.FLOAT_ABS:
                store(op.getOutput(), "fpu_abs(" + fexpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.FLOAT_SQRT:
                store(op.getOutput(), "fpu_sqrt(" + fexpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.FLOAT_EQUAL:
            case PcodeOp.FLOAT_NOTEQUAL:
            case PcodeOp.FLOAT_LESS:
            case PcodeOp.FLOAT_LESSEQUAL: {
                String sgn = oc == PcodeOp.FLOAT_EQUAL ? "==" : oc == PcodeOp.FLOAT_NOTEQUAL ? "!="
                    : oc == PcodeOp.FLOAT_LESS ? "<" : "<=";
                store(op.getOutput(), "(" + fexpr(op.getInput(0)) + " " + sgn + " " + fexpr(op.getInput(1)) + ")", sb);
                return;
            }
            case PcodeOp.FLOAT_NAN:
                store(op.getOutput(), "fpu_isnan(" + fexpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.FLOAT_CEIL:
                store(op.getOutput(), "fpu_ceil(" + fexpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.FLOAT_FLOOR:
                store(op.getOutput(), "fpu_floor(" + fexpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.FLOAT_INT2FLOAT: {
                Varnode in = op.getInput(0);
                String h = in.getSize() <= 4 ? "fpu_from_i32((int32_t)(" : "fpu_from_i64((int64_t)(";
                store(op.getOutput(), h + expr(in, in.getSize()) + "))", sb);
                return;
            }
            case PcodeOp.FLOAT_FLOAT2FLOAT: {
                Varnode in = op.getInput(0);
                String e;
                if (in.getSize() == 10) e = fexpr(in);
                else if (in.getSize() == 4) e = "fpu_from_f32((uint32_t)(" + expr(in, 4) + "))";
                else e = "fpu_from_f64((uint64_t)(" + expr(in, 8) + "))";
                store(op.getOutput(), e, sb);
                return;
            }
            case PcodeOp.FLOAT_ROUND:
                store(op.getOutput(), "fpu_round(" + fexpr(op.getInput(0)) + ")", sb);
                return;
            case PcodeOp.FLOAT_TRUNC: {
                int outSize = op.getOutput().getSize();
                String h = outSize <= 4 ? "fpu_to_i32(" : "fpu_to_i64(";
                store(op.getOutput(), h + fexpr(op.getInput(0)) + ")", sb);
                return;
            }
            case PcodeOp.CAST:
                store(op.getOutput(), expr(op.getInput(0), op.getInput(0).getSize()), sb);
                return;
            default:
                unsupported.merge(op.getMnemonic(), 1, Integer::sum);
                sb.append("  /* unsupported ").append(op.getMnemonic()).append(" */\n");
        }
    }

    void emitCallOther(PcodeOp op, StringBuilder sb) {
        int id = (int) op.getInput(0).getOffset();
        String name = currentProgram.getLanguage().getUserDefinedOpName(id);
        if (name == null) name = "?";
        switch (name) {
            case "in": {
                Varnode port = op.getInput(1);
                store(op.getOutput(), "port_in((uint16_t)(" + expr(port, port.getSize()) + "))", sb);
                return;
            }
            case "out": {
                Varnode port = op.getInput(1), value = op.getInput(2);
                sb.append("  port_out((uint16_t)(").append(expr(port, port.getSize())).append("), (uint8_t)(")
                  .append(expr(value, value.getSize())).append("));\n");
                return;
            }
            case "segment": {
                // A selector-based access: DOS/4GW runs in protected mode, so the value
                // is a selector and its base comes from the descriptor table (0 for every
                // selector the loader built for the program, the module's own base for a
                // driver it loads).  sel*16 was the real-mode rule and reads the PSP at
                // 0x240 instead of linear 0.
                Varnode sel = op.getInput(1), off = op.getInput(2);
                store(op.getOutput(), "(uint32_t)(seg_base((uint16_t)(" + expr(sel, sel.getSize())
                    + ")) + (uint32_t)(" + expr(off, off.getSize()) + "))", sb);
                return;
            }
            case "swi": {
                Varnode vec = op.getInput(1);
                int v = (int) vec.getOffset();
                intSites++;
                intVectors[v & 0xff]++;
                sb.append(String.format("  dos_int(0x%02x);\n", v));
                return;
            }
            case "fscale":
                store(op.getOutput(), "fpu_scale(" + fexpr(op.getInput(1)) + ", " + fexpr(op.getInput(2)) + ")", sb);
                return;
            case "ffree":
                sb.append("  fpu_free();\n");
                return;
            case "LOCK":
            case "UNLOCK":
                sb.append("  /* ").append(name).append(" */\n");
                return;
            case "SegmentLimit":
                // LSL/SLDT-style query: the flat image has no descriptor table
                if (op.getOutput() == null) { nullOutput(op, name, sb); return; }
                store(op.getOutput(), "0xffffffffu", sb);
                return;
            case "TaskRegister":
                if (op.getOutput() == null) { nullOutput(op, name, sb); return; }
                store(op.getOutput(), "0", sb);
                return;
            case "LocalDescriptorTableRegister":
                // SLDT: DOS/4GW uses no LDT of its own; a flat image has no descriptors
                if (op.getOutput() == null) { nullOutput(op, name, sb); return; }
                store(op.getOutput(), "0", sb);
                return;
            case "verr":
            case "verw":
                // every selector the guest uses is valid in the flat model, so ZF = 1
                if (op.getOutput() == null) { nullOutput(op, name, sb); return; }
                store(op.getOutput(), "1", sb);
                return;
            default:
                unsupported.merge("callother:" + name, 1, Integer::sum);
                sb.append("  /* unsupported callother ").append(name).append(" */\n");
        }
    }

    /** A userop without a result: the flag-only forms (VERR/VERW, LOCK/UNLOCK) legitimately
     *  have none.  Report the name so a new one cannot slip through unnoticed. */
    void nullOutput(PcodeOp op, String name, StringBuilder sb) {
        unsupported.merge("callother-null:" + name, 1, Integer::sum);
        sb.append("  /* callother ").append(name).append(" without a result */\n");
    }

    PcodeOp followingBranch(PcodeOp cbranch) {
        return null;
    }

    String divCall(String fn, int osz, Varnode a, Varnode b) {
        String w = osz <= 2 ? "32" : osz <= 4 ? "32" : "64";
        String castA = osz <= 2 ? "(uint32_t)" : "(" + ctype(osz) + ")";
        String castB = osz <= 2 ? "(uint32_t)" : "(" + ctype(osz) + ")";
        if (fn.startsWith("s")) {
            castA = "(" + stype(osz) + ")";
            castB = "(" + stype(osz) + ")";
        }
        return fn + w + "(" + castA + "(" + expr(a, a.getSize()) + "), " + castB + "("
            + expr(b, b.getSize()) + "))";
    }

    // ---------------------------------------------------------------------------
    // expressions
    // ---------------------------------------------------------------------------
    static boolean isUnique(Varnode v) {
        return v.getAddress().getAddressSpace().getName().equals("unique");
    }

    static boolean isRegister(Varnode v) {
        return v.getAddress().getAddressSpace().getType() == AddressSpace.TYPE_REGISTER;
    }

    static boolean isRam(Varnode v) {
        return v.getAddress().getAddressSpace().getName().equals("ram");
    }

    /** ST0..ST7 live in g_st[], every other register in g_regs. */
    static int fpuIndex(Varnode v) {
        if (!isRegister(v) || v.getSize() != 10) return -1;
        long o = v.getOffset();
        if (o < 0x1100 || o > 0x1170) return -1;
        return (int) ((o - 0x1100) / 0x10);
    }

    String lvalue(Varnode v) {
        if (isRegister(v)) {
            int i = fpuIndex(v);
            if (i >= 0) return "g_st[" + i + "]";
            int sz = v.getSize();
            // 1/2/4/8-byte registers live in g_regs wherever Ghidra numbers them; a few
            // bodies recovered from pointer tables decode data as SSE instructions
            // (MOVHPS writes XMM2_Qb at 0x1288), so the wider register file has scratch
            // room for them instead of failing to compile.
            if ((sz == 1 || sz == 2 || sz == 4 || sz == 8) && v.getOffset() < 0x1400)
                return "R" + (sz * 8) + "(0x" + Long.toHexString(v.getOffset()) + ")";
            return null;
        }
        if (isUnique(v)) return uniqueName(v);
        return null;
    }

    /** Read `size` bytes at a C address expression.  48-bit reads are the far pointers
     *  a CALLF loads, so widths outside 1/2/4/8 do occur and go through mem_read_n. */
    static String memReadExpr(int size, String addr) {
        switch (size) {
            case 1: return "MEM8(" + addr + ")";
            case 2: return "MEM16(" + addr + ")";
            case 4: return "MEM32(" + addr + ")";
            case 8: return "MEM64(" + addr + ")";
            default: return "mem_read_n(" + addr + ", " + size + ")";
        }
    }

    static String memWriteStmt(int size, String addr, String value) {
        switch (size) {
            case 1: return "MEMW8(" + addr + ", (uint8_t)(" + value + "));";
            case 2: return "MEMW16(" + addr + ", (uint16_t)(" + value + "));";
            case 4: return "MEMW32(" + addr + ", (uint32_t)(" + value + "));";
            case 8: return "MEMW64(" + addr + ", (uint64_t)(" + value + "));";
            default: return "mem_write_n(" + addr + ", " + size + ", (uint64_t)(" + value + "));";
        }
    }

    /** Store `e` into a varnode: a ram varnode is a direct memory write. */
    void store(Varnode out, String e, StringBuilder sb) {
        int sz = out.getSize();
        if (isRam(out)) {
            String a = "0x" + Long.toHexString(out.getOffset());
            sb.append("  ").append(memWriteStmt(sz, a, e)).append('\n');
            return;
        }
        String lv = lvalue(out);
        if (lv == null) {
            unsupported.merge("store-into-" + out.getAddress().getAddressSpace().getName(), 1, Integer::sum);
            sb.append("  /* store into ").append(out).append(" ignored */\n");
            return;
        }
        sb.append("  ").append(lv).append(" = (").append(ctype(sz)).append(")(").append(e).append(");\n");
        /* A segment override is (base + offset) in the p-code, and the base is a
         * variable of its own (FS_OFFSET at 0x110, GS_OFFSET at 0x114).  Loading the
         * selector has to load the base with it: a module the program loads at run time
         * has its own base, and `MOV EAX,FS:[ESI]` then means base+ESI, not ESI. */
        if (isRegister(out) && sz == 2 && (out.getOffset() == 0x108 || out.getOffset() == 0x10a)) {
            long base = out.getOffset() == 0x108 ? 0x110 : 0x114;
            sb.append("  R32(0x").append(Long.toHexString(base))
              .append(") = seg_base(R16(0x").append(Long.toHexString(out.getOffset()))
              .append("));\n");
        }
    }

    /** A value of width `size`: ram varnodes are direct loads. */
    String expr(Varnode v, int size) {
        if (v.isConstant()) {
            long mask = v.getSize() >= 8 ? -1L : (1L << (v.getSize() * 8)) - 1;
            long val = v.getOffset() & mask;
            String lit = v.getSize() >= 8 ? String.format("0x%xULL", val) : String.format("0x%xu", val);
            return v.getSize() <= size ? lit : "(" + ctype(size) + ")(" + lit + ")";
        }
        if (isRam(v)) {
            String m = memReadExpr(v.getSize(), "0x" + Long.toHexString(v.getOffset()));
            return v.getSize() <= size ? m : "(" + ctype(size) + ")(" + m + ")";
        }
        String lv = lvalue(v);
        if (lv == null) {
            unsupported.merge("read-from-" + v.getAddress().getAddressSpace().getName(), 1, Integer::sum);
            return "0";
        }
        if (v.getSize() == size) return lv;
        if (v.getSize() > size) return "(" + ctype(size) + ")(" + lv + ")";
        return "(" + ctype(size) + ")(" + lv + ")";
    }

    /** The address a LOAD/STORE works on. */
    String addressExpr(Varnode addr) {
        if (addr.isConstant()) return String.format("0x%xu", addr.getOffset() & 0xffffffffL);
        if (isRam(addr)) return String.format("0x%xu", addr.getOffset());
        return "(uint32_t)(" + expr(addr, addr.getSize()) + ")";
    }

    String condExpr(Varnode v) { return "(" + expr(v, v.getSize()) + " != 0)"; }

    /** A floating-point value of any width as fpu_t. */
    String fexpr(Varnode v) {
        if (v.getSize() == 10) return expr(v, 10);
        if (v.getSize() == 4) return "fpu_from_f32((uint32_t)(" + expr(v, 4) + "))";
        return "fpu_from_f64((uint64_t)(" + expr(v, 8) + "))";
    }

    // ---------------------------------------------------------------------------
    // AF: Ghidra's x86 language never computes the auxiliary carry.  The byte is
    // derived from a ^ b ^ result (bit 4) in front of the arithmetic, exactly like the
    // 16-bit emitter and the interpreter, so AAA/AAS/DAA/DAS and PUSHF see the truth.
    // ---------------------------------------------------------------------------
    static int auxCarryKind(String m) {
        /* The string compares are subtractions, and the CPU sets AF from them: CMPS from
         * dst - src, SCAS from AL/AX/EAX - ES:[EDI].  Ghidra reports them as `CMPSB.REP`,
         * `CMPSW.REPE`, `SCASD.REPNE`, ... - never as `CMP` - so the switch below missed
         * every one of them and R8(0x204) kept whatever the previous arithmetic left.
         * Measured: an interrupt delivered by the REP charge after the last comparison of
         * the CMPSW.REPE at 0x1F392 pushed EFLAGS with af=1 in the interpreter and af=0 in
         * the translation, one byte of guest stack (0x7A5AC: 06 != 16). */
        if (m.startsWith("CMPS") || m.startsWith("SCAS")) return AUX_SUB;
        switch (m) {
            case "ADD": return AUX_ADD;
            case "ADC": return AUX_ADC;
            case "SUB": case "CMP": return AUX_SUB;
            case "SBB": return AUX_SBB;
            case "INC": return AUX_INC;
            case "DEC": return AUX_DEC;
            case "NEG": return AUX_NEG;
            default: return AUX_NONE;
        }
    }

    static PcodeOp auxCarryAnchor(PcodeOp[] ops, int aux) {
        for (PcodeOp op : ops) {
            int oc = op.getOpcode();
            switch (aux) {
                case AUX_ADD: case AUX_ADC:
                    if (oc == PcodeOp.INT_CARRY) return op;
                    break;
                case AUX_SUB: case AUX_SBB: case AUX_DEC:
                    if (oc == PcodeOp.INT_SBORROW) return op;
                    break;
                case AUX_INC:
                    if (oc == PcodeOp.INT_SCARRY) return op;
                    break;
                case AUX_NEG:
                    if (oc == PcodeOp.INT_2COMP) return op;
                    break;
            }
        }
        return null;
    }

    void emitAuxCarry(int aux, PcodeOp op, StringBuilder sb) {
        afEmitted++;
        String a, b, sum;
        int sz = op.getInput(0).getSize();
        switch (aux) {
            case AUX_ADD: case AUX_ADC: case AUX_INC: {
                a = expr(op.getInput(0), sz);
                b = aux == AUX_INC ? "0x1u" : expr(op.getInput(1), sz);
                sum = aux == AUX_ADC ? "((" + a + ") + (" + b + ") + R8(0x200))" : "((" + a + ") + (" + b + "))";
                break;
            }
            case AUX_NEG: {
                b = expr(op.getInput(0), sz);
                a = "0x0u";
                sum = "(0x0u - (" + b + "))";
                break;
            }
            default: {
                a = expr(op.getInput(0), sz);
                b = aux == AUX_DEC ? "0x1u" : expr(op.getInput(1), sz);
                sum = aux == AUX_SBB ? "((" + a + ") - (" + b + ") - R8(0x200))" : "((" + a + ") - (" + b + "))";
                break;
            }
        }
        sb.append("  R8(0x204) = (uint8_t)((((").append(a).append(") ^ (").append(b).append(") ^ ")
          .append(sum).append(") & 0x10) ? 1 : 0);\n");
    }
}
