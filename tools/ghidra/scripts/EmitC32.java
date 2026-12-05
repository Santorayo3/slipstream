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
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.AddressSpace;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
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

    // ---- statistics ------------------------------------------------------------
    int opCount, insnCount, fallThroughs, cutShort, cutShortDead, auxMissing, afEmitted, intSites,
        indirectCalls, computedJumps, x87Insns, farCalls;
    int[] intVectors = new int[256];
    Map<String, Integer> unsupported = new TreeMap<>();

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

        // ---- header ---------------------------------------------------------
        StringBuilder decls = new StringBuilder();
        for (Function f : functions)
            decls.append(String.format("void fn_%08x(void);\n", f.getEntryPoint().getOffset()));

        StringBuilder dispatch = new StringBuilder();
        dispatch.append("/* Address -> function table.  A call or a computed jump may land in the\n");
        dispatch.append(" * middle of a body (the original code calls shared tails and switch tables), so\n");
        dispatch.append(" * the offset is kept in g_entry and the function re-enters at the matching label. */\n");
        dispatch.append("struct fn_entry { uint32_t start, end; void (*fn)(void); };\n");
        dispatch.append("static const struct fn_entry g_fns[] = {\n");
        for (Function f : functions) {
            long s = f.getEntryPoint().getOffset();
            // a function recovered from a pointer table can end up with an empty body
            ghidra.program.model.address.Address max = f.getBody().getMaxAddress();
            long e = max == null ? s : max.getOffset();
            dispatch.append(String.format("  { 0x%08xu, 0x%08xu, fn_%08x },\n", s, e, s));
        }
        dispatch.append("};\n\n");
        dispatch.append("static const struct fn_entry *find_fn(uint32_t off)\n{\n");
        dispatch.append("  int lo = 0, hi = (int)(sizeof g_fns / sizeof g_fns[0]) - 1;\n");
        dispatch.append("  while (lo <= hi) {\n");
        dispatch.append("    int mid = (lo + hi) / 2;\n");
        dispatch.append("    if (off < g_fns[mid].start) hi = mid - 1;\n");
        dispatch.append("    else if (off > g_fns[mid].end) lo = mid + 1;\n");
        dispatch.append("    else return &g_fns[mid];\n");
        dispatch.append("  }\n");
        dispatch.append("  return 0;\n");
        dispatch.append("}\n\n");
        dispatch.append("void call_near(uint32_t off)\n{\n");
        dispatch.append("  const struct fn_entry *f = find_fn(off);\n");
        dispatch.append("  if (!f) { bad_call(off); return; }\n");
        dispatch.append("  if (off != f->start) g_entry = off;\n");
        dispatch.append("  f->fn();\n");
        dispatch.append("  g_entry = 0;\n");
        dispatch.append("}\n\n");
        dispatch.append("/* A computed jump is a tail transfer: the target's RET pops the return address\n");
        dispatch.append(" * that the caller of this function pushed. */\n");
        dispatch.append("void jump_to(uint32_t off)\n{\n");
        dispatch.append("  call_near(off);\n");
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
            for (Function f : functions) {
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
                pf.print(emitFunction(f));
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
            h.println("void call_near(uint32_t offset);");
            h.println("void jump_to(uint32_t offset);");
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
        r.append(String.format("functions        : %d in %d output file(s)%n", functions.size(),
            new File(outDir, base + "_p000.c").exists() ? part + 1 : part));
        r.append(String.format("instructions     : %d%n", insnCount));
        r.append(String.format("p-code ops       : %d%n", opCount));
        r.append(String.format("fall throughs    : %d%n", fallThroughs));
        r.append(String.format("bodies cut short : %d continue at the next instruction, %d have nothing to"
            + " continue in%n", cutShort, cutShortDead));
        r.append(String.format("AF carry helpers : %d emitted, %d flag-setting instructions without an anchor%n",
            afEmitted, auxMissing));
        r.append(String.format("INT sites        : %d%n", intSites));
        for (int v = 0; v < 256; v++)
            if (intVectors[v] > 0) r.append(String.format("  int 0x%-2x        : %d%n", v, intVectors[v]));
        r.append(String.format("indirect calls   : %d%n", indirectCalls));
        r.append(String.format("computed jumps   : %d%n", computedJumps));
        r.append(String.format("far calls        : %d%n", farCalls));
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
    // function body
    // =========================================================================
    String emitFunction(Function f) {
        functionEntry = f.getEntryPoint().getOffset();
        currentFunctionName = String.format("fn_%08x", functionEntry);
        uniqueVars.clear();
        branchTargets.clear();
        labels.clear();
        loopHeads.clear();
        funcAddrs.clear();

        List<Instruction> insns = new ArrayList<>();
        for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true)) insns.add(i);

        StringBuilder sb = new StringBuilder();
        if (insns.isEmpty()) {
            sb.append(String.format("// %s  (0x%08x, 0 bytes) - no instructions\n", f.getName(), functionEntry));
            sb.append(String.format("void fn_%08x(void)\n{\n  ENTRY(0x%08x);\n  bad_call(0x%08x);\n}\n\n",
                functionEntry, functionEntry, functionEntry));
            return sb.toString();
        }
        functionEnd = insns.get(insns.size() - 1).getMaxAddress().getOffset() + 1;
        for (Instruction i : insns) funcAddrs.add(i.getAddress().getOffset());

        // pass 1: unique temporaries, branch targets, loop heads
        for (Instruction i : insns)
            for (PcodeOp op : i.getPcode()) collectOp(op);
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
                    if (t <= i.getAddress().getOffset() && funcAddrs.contains(t)) loopHeads.add(t);
                }

        sb.append(String.format("// %s  (0x%08x, %d bytes, %d instructions)\n", f.getName(), functionEntry,
            f.getBody().getNumAddresses(), insns.size()));
        sb.append("void ").append(currentFunctionName).append("(void)\n{\n");
        sb.append(String.format("  ENTRY(0x%08x);\n", functionEntry));
        for (var e : uniqueVars.entrySet())
            sb.append("  ").append(ctype(e.getValue())).append(' ').append(e.getKey()).append(";\n");

        // A call or jump may enter anywhere in the body: keep a label and a g_entry
        // case for every instruction so call_near() can re-enter it.
        sb.append("  if (g_entry) {\n    switch (g_entry) {\n");
        for (long t : branchTargets)
            sb.append(String.format("      case 0x%08xu: g_entry = 0; goto L_%08x;\n", t, t));
        sb.append("      default: bad_entry(g_entry); g_entry = 0; break;\n    }\n  }\n");

        for (Instruction i : insns) {
            long ia = i.getAddress().getOffset();
            if (labels.contains(ia)) {
                sb.append(String.format("L_%08x:\n", ia));
                if (loopHeads.contains(ia)) sb.append("  host_poll();\n");
            }
            insnCount++;
            emitInstruction(i, sb);
        }
        String lastM = insns.get(insns.size() - 1).getMnemonicString().toUpperCase();
        boolean lastTerminates = lastM.startsWith("RET") || lastM.startsWith("IRET")
            || lastM.equals("JMP") || lastM.equals("JMPF") || lastM.equals("HLT");
        // A body that runs off its end continues in the next function (shared tails):
        // call the successor, which returns through the RET that pops our caller's frame.
        if (!lastTerminates) {
            if (functionEntries.contains(functionEnd)) {
                sb.append(String.format("  fn_%08x();\n", functionEnd));
                fallThroughs++;
            }
            else if (currentProgram.getListing().getInstructionAt(toAddr(functionEnd)) != null) {
                // the analysis cut this body short where the original kept going: transfer
                // to the next instruction instead of returning silently
                sb.append(String.format("  /* body cut short at 0x%08x - continue there */\n", functionEnd));
                sb.append(String.format("  jump_to(0x%08xu);\n  return;\n", functionEnd));
                cutShort++;
            }
            else {
                sb.append(String.format("  /* falls off the end at 0x%08x without a function to continue in */\n", functionEnd));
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

    // =========================================================================
    // instructions
    // =========================================================================
    void emitInstruction(Instruction insn, StringBuilder sb) {
        String m = insn.getMnemonicString().toUpperCase();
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
            for (PcodeOp op : insn.getPcode())
                if (op.getOpcode() != PcodeOp.RETURN) emitOp(op, sb);
            sb.append("  return;\n");
            return;
        }
        if (m.startsWith("CALLF")) { emitFarCall(insn, sb); return; }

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
        for (PcodeOp op : ops) {
            if (op == auxAt) emitAuxCarry(aux, op, sb);
            emitOp(op, sb);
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

    void emitFarCall(Instruction insn, StringBuilder sb) {
        farCalls++;
        Varnode target = null;
        for (PcodeOp op : insn.getPcode()) {
            int oc = op.getOpcode();
            if (oc == PcodeOp.CALLIND) { target = op.getInput(0); continue; }
            if (oc == PcodeOp.CALL || oc == PcodeOp.BRANCH || oc == PcodeOp.CBRANCH
                || oc == PcodeOp.RETURN) continue;
            emitOp(op, sb);
        }
        // DOS/4GW far call: the 48-bit pointer sits at the address the CALLIND names; the
        // CS:retaddr push above is what the callee's RETF pops.
        sb.append("  call_far((uint32_t)(")
          .append(target == null ? "0" : expr(target, target.getSize())).append("));\n");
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
                      .append(String.format(") { jump_to(0x%08xu); return; }\n", t));
                }
                else {
                    sb.append(String.format("  jump_to(0x%08xu);\n  return;\n", t));
                }
                return;
            }
            case PcodeOp.CALL: {
                long t = op.getInput(0).getOffset();
                if (functionEntries.contains(t)) sb.append(String.format("  fn_%08x();\n", t));
                else sb.append(String.format("  call_near(0x%08xu);\n", t));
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
                sb.append("  jump_to((uint32_t)(").append(expr(t, t.getSize())).append("));\n  return;\n");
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
            case PcodeOp.INT_MULT:
                store(op.getOutput(), "(uint64_t)(" + expr(op.getInput(0), osz) + ") * (uint64_t)("
                    + expr(op.getInput(1), osz) + ")", sb);
                return;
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
