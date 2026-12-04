// Tubular: translate the whole program from Ghidra p-code to C (static recompilation).
//
// Every Ghidra function becomes a C function; registers live in one flat byte array
// (so AL/AH/AX aliasing is automatic), memory is the emulated 1 MiB DOS image and
// the x86 segment operator becomes "base*16 + offset" at runtime.  Calls become C
// calls, jumps become gotos, INT becomes dos_int(vector).
//
//   arg0 = output C file
//   arg1 = output header file
//   arg2 = entry function address (hex, default 0x10)
//
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSpace;
import ghidra.program.model.lang.Register;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.pcode.PcodeOp;
import ghidra.program.model.pcode.Varnode;
import java.io.BufferedWriter;
import java.io.File;
import java.io.FileWriter;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.TreeSet;

public class EmitC extends GhidraScript {

    static final String[] CTYPE = { "", "uint8_t", "uint16_t", "", "uint32_t", "", "", "", "uint64_t" };

    StringBuilder body = new StringBuilder();
    Map<String, Integer> uniqueVars = new LinkedHashMap<>();   // var name -> widest byte size seen
    Set<Long> branchTargets = new TreeSet<>();
    Set<Long> loopHeads = new TreeSet<>();   // branch targets of backward jumps
    Set<Long> funcAddrs = new TreeSet<>();   // instruction addresses of the function being emitted
    Set<Long> functionEntries = new TreeSet<>();   // entry point of every function
    Set<Long> programTargets = new TreeSet<>();    // every branch/jump/call target in the program
    int fallThroughs;
    int auxMissing;                  // flag-setting instructions with no carry helper op
    Set<String> unsupported = new LinkedHashSet<>();
    final List<long[]> relocs = new ArrayList<>();
    long curStart, curEnd;
    List<Long> callTargets = new ArrayList<>();
    long functionEntry;
    long functionEnd;
    String currentFunctionName;
    int opCount = 0;

    static String ctype(int size) {
        return size >= 0 && size < CTYPE.length && !CTYPE[size].isEmpty() ? CTYPE[size] : "uint" + size + "_t";
    }

    /** the C emitter only models 8/16/32/64 bit values; anything else comes from bytes
     *  that are not really code (x87 state in a data table), so those ops are skipped */
    static boolean narrowEnough(PcodeOp op) {
        if (op.getOutput() != null && !narrowEnough(op.getOutput().getSize())) return false;
        for (Varnode v : op.getInputs())
            if (!narrowEnough(v.getSize())) return false;
        return true;
    }

    static boolean narrowEnough(int size) {
        return size == 1 || size == 2 || size == 4 || size == 8;
    }

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File cFile = new File(a[0]);
        File hFile = new File(a[1]);
        long entry = a.length > 2 ? Long.decode(a[2]) : 0x10L;
        if (a.length > 3) {
            for (String line : java.nio.file.Files.readAllLines(new File(a[3]).toPath())) {
                int eq = line.indexOf('=');
                if (eq < 0 || !line.startsWith("reloc=")) continue;
                String[] f = line.substring(eq + 1).split(",");
                relocs.add(new long[] { Long.decode(f[0]), Long.decode(f[1]) });
            }
        }
        cFile.getParentFile().mkdirs();

        List<Function> functions = new ArrayList<>();
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) functions.add(f);

        // Every address the program jumps, branches or calls to.  A function body can be
        // entered in the middle (shared tails: 0000:2e8c and 0000:2e97 belong to the body
        // of 0000:2e8b but are also jumped to from 0000:2e4f / 0000:2e89), so those
        // addresses need a label even though they are not branch targets of their own body.
        for (Function f : functions)
            for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true))
                for (PcodeOp op : i.getPcode()) {
                    int oc = op.getOpcode();
                    if (oc != PcodeOp.BRANCH && oc != PcodeOp.CBRANCH && oc != PcodeOp.CALL) continue;
                    Varnode t = op.getInput(0);
                    if (t.isConstant() || t.isAddress()) programTargets.add(t.getOffset());
                }

        StringBuilder decls = new StringBuilder();
        for (Function f : functions) {
            decls.append(String.format("void fn_%06x(void);\n", f.getEntryPoint().getOffset()));
            functionEntries.add(f.getEntryPoint().getOffset());
        }

        StringBuilder dispatch = new StringBuilder();
        dispatch.append("/* Address -> function table.  A call may land in the middle of a function\n");
        dispatch.append(" * body (the original code jumps or calls there), so the offset is kept in\n");
        dispatch.append(" * g_entry and the function re-enters at the matching label. */\n");
        dispatch.append("struct fn_entry { uint16_t start, end; void (*fn)(void); };\n");
        dispatch.append("static const struct fn_entry g_fns[] = {\n");
        for (Function f : functions) {
            long s = f.getEntryPoint().getOffset();
            long e = f.getBody().getMaxAddress().getOffset();
            dispatch.append(String.format("  { 0x%04x, 0x%04x, fn_%06x },\n", s & 0xFFFF, e & 0xFFFF, s));
        }
        dispatch.append("};\n\n");
        dispatch.append("void call_near(uint16_t off)\n{\n");
        dispatch.append("  int lo = 0, hi = (int)(sizeof g_fns / sizeof g_fns[0]) - 1;\n");
        dispatch.append("  while (lo <= hi) {\n");
        dispatch.append("    int mid = (lo + hi) / 2;\n");
        dispatch.append("    if (off < g_fns[mid].start) hi = mid - 1;\n");
        dispatch.append("    else if (off > g_fns[mid].end) lo = mid + 1;\n");
        dispatch.append("    else {\n");
        dispatch.append("      if (off != g_fns[mid].start) g_entry = off;\n");
        dispatch.append("      g_fns[mid].fn();\n");
        dispatch.append("      g_entry = 0;\n");
        dispatch.append("      return;\n");
        dispatch.append("    }\n");
        dispatch.append("  }\n");
        dispatch.append("  bad_call(off);\n");
        dispatch.append("}\n\n");

        for (Function f : functions) emitFunction(f);

        try (PrintWriter h = new PrintWriter(new BufferedWriter(new FileWriter(hFile), 1 << 16))) {
            h.println("/* generated by tools/ghidra/scripts/EmitC.java - do not edit */");
            h.println("#ifndef TUBULAR_RECOMP_H");
            h.println("#define TUBULAR_RECOMP_H");
            h.println("#include \"cpu16.h\"");
            h.println();
            h.print(decls);
            h.println();
            h.printf("#define RECOMP_ENTRY fn_%06x\n", entry);
            h.println("void call_near(uint16_t off);");
            h.println("#endif");
        }

        try (PrintWriter c = new PrintWriter(new BufferedWriter(new FileWriter(cFile), 1 << 20))) {
            c.println("/* generated by tools/ghidra/scripts/EmitC.java - do not edit */");
            c.println("#include \"recomp.h\"");
            c.println();
            c.print(dispatch);
            c.print(body);
        }
        println("EmitC: " + functions.size() + " functions, " + opCount + " p-code ops");
        if (fallThroughs > 0) println("EmitC: " + fallThroughs + " functions fall through into the next");
        if (auxMissing > 0) println("EmitC: " + auxMissing + " flag-setting instructions without a"
            + " carry helper op (no AF emitted - check the p-code shape)");
        println("EmitC: " + programTargets.size() + " branch/call targets, 2e97 in set = " + programTargets.contains(0x2e97L));
        if (!unsupported.isEmpty()) println("EmitC: unsupported ops: " + unsupported);
    }

    void emitFunction(Function f) {
        functionEntry = f.getEntryPoint().getOffset();
        currentFunctionName = String.format("fn_%06x", functionEntry);
        uniqueVars.clear();
        branchTargets.clear();
        loopHeads.clear();
        funcAddrs.clear();

        List<Instruction> insns = new ArrayList<>();
        for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true)) insns.add(i);
        if (insns.isEmpty()) {
            // a function whose body holds no code (a byte between two functions that the
            // analysis turned into a function anyway): keep the entry so the dispatch
            // table stays complete, but any call into it is a real error
            body.append(String.format("// %s  (%06x, 0 bytes) - no instructions\n",
                f.getName(), functionEntry));
            body.append(String.format("void fn_%06x(void)\n{\n  ENTRY(0x%06x);\n"
                + "  bad_call(0x%06x);\n}\n\n", functionEntry, functionEntry, functionEntry));
            return;
        }
        functionEnd = insns.get(insns.size() - 1).getMaxAddress().getOffset() + 1;
        for (Instruction i : insns) {
            long a = i.getAddress().getOffset();
            if (a <= 0xffff) funcAddrs.add(a);      // 00ffcb's "function" runs past the code
        }

        // first pass: branch targets and unique temporaries
        for (Instruction i : insns) {
            boolean cf = isControlFlowInstruction(i);
            for (PcodeOp op : i.getPcode()) collectOp(op, cf);
        }
        // A call or jump may enter the body anywhere the program computes at run time
        // (jump tables, script handlers, shared tails), so every instruction address is
        // a possible entry and gets a label and a case in the g_entry switch.
        for (long a : funcAddrs) if (a > functionEntry && a <= 0xffff) branchTargets.add(a);
        for (Instruction i : insns)
            for (PcodeOp op : i.getPcode())
                if (op.getOpcode() == PcodeOp.BRANCH || op.getOpcode() == PcodeOp.CBRANCH) {
                    long t = op.getInput(0).getOffset();
                    // a self-branch (LOOP $, the classic delay loop) is a loop head too
                    if (t <= i.getAddress().getOffset() && funcAddrs.contains(t)) loopHeads.add(t);
                }

        StringBuilder sb = new StringBuilder();
        sb.append("// ").append(f.getName()).append(String.format("  (%06x, %d bytes)\n", functionEntry,
            f.getBody().getNumAddresses()));
        sb.append("void ").append(currentFunctionName).append("(void)\n{\n");
        sb.append(String.format("  ENTRY(0x%06x);\n", functionEntry));
        for (var e : uniqueVars.entrySet())
            sb.append("  ").append(ctype(e.getValue())).append(' ').append(e.getKey()).append(";\n");
        // A call or jump may enter in the middle of the body (the original code calls
        // shared tails and script handlers out of pointer tables).  The switch turns the
        // offset kept in g_entry into a goto; anything else is not an instruction of this
        // function and is reported instead of silently running from the entry.
        sb.append("  if (g_entry) {\n    switch (g_entry) {\n");
        for (long t : branchTargets)
            sb.append(String.format("      case 0x%06x: g_entry = 0; goto L_%06x;\n", t, t));
        sb.append("      default: bad_entry(g_entry); g_entry = 0; break;\n    }\n  }\n");

        for (Instruction i : insns) {
            long ia = i.getAddress().getOffset();
            curStart = ia; curEnd = ia + i.getLength();
            if (branchTargets.contains(ia)) {
                sb.append(String.format("L_%06x:\n", ia));
                // host services are polled at loop heads only: polling in the middle of a
                // comparison would let the guest's interrupt handler clobber the flags the
                // branch is about to read
                if (loopHeads.contains(ia)) sb.append("  host_poll();\n");
            }
            String mnemonic = i.getMnemonicString().toUpperCase();
            if (mnemonic.equals("CLI")) sb.append("  g_iflag = 0;\n");
            else if (mnemonic.equals("STI")) sb.append("  g_iflag = 1;\n");
            if (isControlFlowInstruction(i)) emitControlFlow(i, sb);
            else {
                PcodeOp[] ops = i.getPcode();
                int aux = auxCarryKind(mnemonic);
                PcodeOp auxAt = aux == AUX_NONE ? null : auxCarryAnchor(ops, aux);
                if (aux != AUX_NONE && auxAt == null) auxMissing++;
                for (PcodeOp op : ops) {
                    if (op == auxAt) emitAuxCarry(aux, op, sb);
                    emitOp(op, sb);
                }
            }
        }
        // A body that runs off its end continues in the next function: the program has
        // shared tails (0000:079a has no RET of its own, it falls into 0000:079e).  Call
        // the successor instead of returning, so its RET pops the return address.
        Instruction lastInsn = insns.get(insns.size() - 1);
        String lastM = lastInsn.getMnemonicString().toUpperCase();
        boolean endsControlFlow = lastM.startsWith("RET") || lastM.equals("IRET")
            || lastM.equals("IRETD") || lastM.equals("JMP") || lastM.equals("HLT");
        if (!endsControlFlow && functionEntries.contains(functionEnd)) {
            sb.append(String.format("  fn_%06x();\n", functionEnd));
            fallThroughs++;
        }
        else if (!endsControlFlow) {
            // The analyzer can cut a body short when the pre-disassembly sweep started on
            // the wrong byte (a 0x00 pad in front of the function), so the C below would
            // silently lose the rest of the function - say so, and how to fix it.
            println(String.format("EmitC: fn_%06x ends at %06x without control flow and is not"
                + " followed by a function (body cut short - see 'force' in the entry list)",
                functionEntry, functionEnd));
        }
        sb.append("}\n\n");
        body.append(sb);
    }

    boolean isControlFlowInstruction(Instruction i) {
        String m = i.getMnemonicString().toUpperCase();
        return m.equals("CALL") || m.equals("CALLF") || m.equals("RET") || m.equals("RETF")
            || m.equals("RETN") || m.equals("INT") || m.equals("INTO") || m.equals("IRET")
            || m.equals("IRETD") || m.equals("JMP") || m.endsWith("F");
    }

    /* ---- the auxiliary carry ------------------------------------------------------
     * Ghidra's x86 language never computes AF ("# AF not implemented" in ia.sinc), so
     * ADD/ADC/SUB/SBB/CMP/INC/DEC/NEG leave the runtime's AF byte untouched and AAA, AAS,
     * DAA, DAS and PUSHF read a stale value.  The game's digit printer uses AAA
     * (PART2:5ec5) to carry a decimal score, so this has to be right.
     *
     * The byte is computed here, exactly like src/oracle/cpu86.c: the carry out of bit 3
     * is bit 4 of (a ^ b ^ result) for addition and for subtraction.  The statement is
     * emitted in front of the p-code op that has both operands ready and before it
     * overwrites them (the INT_CARRY/INT_SBORROW/INT_SCARRY helper op Ghidra puts ahead
     * of the arithmetic), so ADC/SBB still see the incoming CF. */
    static final int AUX_NONE = 0, AUX_ADD = 1, AUX_ADC = 2, AUX_SUB = 3, AUX_SBB = 4,
                     AUX_INC = 5, AUX_DEC = 6, AUX_NEG = 7;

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
        String a, b, sum;
        switch (aux) {
            case AUX_ADD: case AUX_ADC: case AUX_INC: {
                a = unsignedExpr(op.getInput(0), op.getInput(0).getSize());
                b = aux == AUX_INC ? "0x1" : unsignedExpr(op.getInput(1), op.getInput(1).getSize());
                sum = aux == AUX_ADC ? "(" + a + " + " + b + " + R8(0x200))" : "(" + a + " + " + b + ")";
                break;
            }
            case AUX_NEG: {
                b = unsignedExpr(op.getInput(0), op.getInput(0).getSize());
                a = "0x0";
                sum = "(0x0 - " + b + ")";
                break;
            }
            default: {
                a = unsignedExpr(op.getInput(0), op.getInput(0).getSize());
                b = (aux == AUX_DEC) ? "0x1" : unsignedExpr(op.getInput(1), op.getInput(1).getSize());
                sum = aux == AUX_SBB ? "(" + a + " - " + b + " - R8(0x200))" : "(" + a + " - " + b + ")";
                break;
            }
        }
        sb.append("  R8(0x204) = (uint8_t)(((").append(a).append(") ^ (").append(b)
          .append(") ^ ").append(sum).append(") & 0x10 ? 1 : 0);\n");
    }

    void emitControlFlow(Instruction insn, StringBuilder sb) {
        String m = insn.getMnemonicString().toUpperCase();
        PcodeOp[] ops = insn.getPcode();
        String indent = "";

        if (m.equals("INT")) {
            int vec = (int) ((ghidra.program.model.scalar.Scalar) insn.getOpObjects(0)[0]).getUnsignedValue();
            sb.append("  dos_int(0x").append(Integer.toHexString(vec)).append(");\n");
            return;
        }
        if (m.equals("INTO")) { sb.append("  dos_int(4);\n"); return; }
        if (m.startsWith("RET")) {
            // CALL leaves the return address on the guest stack (its p-code moves SP and
            // stores it), so the RET has to pop it again before returning to the C caller.
            // Without the pop the guest stack drifts down by two bytes per call and every
            // later PUSH/POP pair reads the wrong slot.  Only the stack adjustment is
            // emitted - the address that was popped is implicit (we return to the C frame).
            for (PcodeOp op : ops) {
                Varnode out = op.getOutput();
                if (out == null) continue;
                if (out.getAddress().getAddressSpace().getType() != AddressSpace.TYPE_REGISTER) continue;
                if (out.getOffset() != 0x10 || out.getSize() != 2) continue;   // SP
                emitOp(op, sb);
            }
            sb.append("  return;\n");
            return;
        }
        // IRET returns to the interrupted code, which the runtime already arranged for
        // when it delivered the interrupt: nothing was pushed, so nothing is popped here
        if (m.equals("IRET") || m.equals("IRETD")) { sb.append("  return;\n"); return; }

        PcodeOp branch = null, cbranch = null, call = null, callind = null;
        for (PcodeOp op : ops) {
            if (op.getOpcode() == PcodeOp.BRANCH) branch = op;
            else if (op.getOpcode() == PcodeOp.CBRANCH) cbranch = op;
            else if (op.getOpcode() == PcodeOp.CALL) call = op;
            else if (op.getOpcode() == PcodeOp.CALLIND) callind = op;
        }

        if (call != null || callind != null) {
            // the target of an indirect call is prepared by ordinary p-code ops of the
            // same instruction (COPY into a temporary), so those must be emitted first
            for (PcodeOp op : ops) {
                int oc = op.getOpcode();
                if (oc == PcodeOp.CALL || oc == PcodeOp.CALLIND || oc == PcodeOp.BRANCH
                    || oc == PcodeOp.CBRANCH || oc == PcodeOp.RETURN || oc == PcodeOp.BRANCHIND)
                    continue;
                emitOp(op, sb);
            }
            Varnode target = call != null ? call.getInput(0) : callind.getInput(0);
            if (target.isConstant() || target.isAddress()) {
                long t = target.getOffset();
                // a target that is not a function entry is still reachable: call_near()
                // re-enters the enclosing function at the matching label
                if (functionEntries.contains(t))
                    sb.append(String.format("  fn_%06x();\n", t));
                else
                    sb.append("  call_near((uint16_t)0x").append(Long.toHexString(t)).append(");\n");
            }
            else {
                sb.append("  call_near((uint16_t)(").append(signedExpr(target, 2)).append("));\n");
            }
            return;
        }
        if (cbranch != null) {
            long t = cbranch.getInput(0).getOffset();
            String c = cond(cbranch.getInput(1));
            if (funcAddrs.contains(t)) {
                sb.append("  if (").append(c).append(") goto L_")
                  .append(String.format("%06x", t)).append(";\n");
            }
            else {
                sb.append("  if (").append(c).append(") { jump_out(0x")
                  .append(Long.toHexString(t)).append("); return; }\n");
            }
            if (branch != null)
                sb.append(gotoTo(branch.getInput(0).getOffset()));
            return;
        }
        if (branch != null) {
            long t = branch.getInput(0).getOffset();
            if (funcAddrs.contains(t)) {
                sb.append(gotoTo(t));
            }
            else {
                sb.append("  jump_out(0x").append(Long.toHexString(t)).append(");\n  return;\n");
            }
            return;
        }
        // anything else (CLI/STI/HLT/string ops in a leftover control-flow mnemonic): keep the ops
        for (PcodeOp op : ops) emitOp(op, sb);
    }

    void collectOp(PcodeOp op, boolean skipUnique) {
        if (!narrowEnough(op)) return;
        Varnode out = op.getOutput();
        if (out != null) {
            if (out.getAddress().getAddressSpace().getName().equals("unique"))
                addUnique(out);
        }
        for (Varnode in : op.getInputs())
            if (in.getAddress().getAddressSpace().getName().equals("unique"))
                addUnique(in);
        if (op.getOpcode() == PcodeOp.BRANCH || op.getOpcode() == PcodeOp.CBRANCH) {
            long t = op.getInput(0).getOffset();
            if (t >= functionEntry && t < functionEnd && t <= 0xffff) branchTargets.add(t);
        }
    }

    /** A unique varnode is a scratch *storage* location: Ghidra reads the same offset
     *  at different widths to truncate it (a 2-byte read of a 4-byte temporary), so the
     *  C variable is one variable of the widest size and narrower reads cast it. */
    void addUnique(Varnode v) {
        uniqueVars.merge(uniqueName(v), v.getSize(), Math::max);
    }

    static String uniqueName(Varnode v) {
        return "u" + Long.toHexString(v.getOffset());
    }

    String lvalue(Varnode v) {
        AddressSpace sp = v.getAddress().getAddressSpace();
        if (sp.getType() == AddressSpace.TYPE_REGISTER)
            return "R" + (v.getSize() * 8) + "(" + "0x" + Long.toHexString(v.getOffset()) + ")";
        if (sp.getName().equals("unique")) return uniqueName(v);
        throw new RuntimeException("no lvalue for " + v);
    }

    static String imm(Varnode v) {
        long val = v.getOffset();
        if (v.getSize() >= 8) return String.format("0x%xULL", val);
        return String.format("0x%x", val & ((1L << (v.getSize() * 8)) - 1));
    }

    /** same as imm(), but a relocated segment word gets the runtime load segment added */
    String immExpr(Varnode v) {
        long mask = v.getSize() >= 8 ? -1L : ((1L << (v.getSize() * 8)) - 1);
        long val = v.getOffset() & mask;
        for (long[] r : relocs)
            if (r[0] >= curStart && r[0] < curEnd && r[1] == val)
                return String.format("(0x%x + g_cs)", val);
        return imm(v);
    }

    String unsignedExpr(Varnode v, int size) {
        AddressSpace sp = v.getAddress().getAddressSpace();
        if (sp.getName().equals("const")) {
            String i = immExpr(v);
            return v.getSize() == size ? i : "(" + ctype(size) + ")" + i;
        }
        String e = lvalue(v);
        return v.getSize() == size ? e : "(" + ctype(size) + ")" + e;
    }

    String signedExpr(Varnode v, int size) {
        String st = size == 1 ? "int8_t" : size == 2 ? "int16_t" : size == 4 ? "int32_t" : "int64_t";
        return "(" + st + ")(" + unsignedExpr(v, size) + ")";
    }

    String cond(Varnode v) {
        return "(" + unsignedExpr(v, v.getSize()) + " != 0)";
    }

    String memRead(int size, Varnode addr) {
        String a = "0x" + Long.toHexString(addr.getOffset());
        if (addr.isConstant()) return "MEM" + (size * 8) + "(" + a + ")";
        return "MEM" + (size * 8) + "((uint32_t)(" + unsignedExpr(addr, 4) + "))";
    }

    void emitOp(PcodeOp op, StringBuilder sb) {
        opCount++;
        if (!narrowEnough(op)) {
            unsupported.add(op.getMnemonic() + "(unsupported width)");
            sb.append("  /* skipped ").append(op.getMnemonic()).append(" */\n");
            return;
        }
        int osz = op.getOutput() == null ? 0 : op.getOutput().getSize();
        String out = op.getOutput() == null ? null : lvalue(op.getOutput());
        String o = osz > 0 ? "(" + ctype(osz) + ")" : "";
        switch (op.getOpcode()) {
            case PcodeOp.COPY:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(";\n");
                return;
            case PcodeOp.LOAD: {
                long spaceId = op.getInput(0).getOffset();
                AddressSpace sp = currentProgram.getAddressFactory().getAddressSpace((int) spaceId);
                String space = sp == null ? "?" : sp.getName();
                Varnode addr = op.getInput(1);
                if (space.equals("ram")) sb.append("  ").append(out).append(" = ").append(memRead(osz, addr)).append(";\n");
                else if (space.equals("const"))
                    sb.append("  ").append(out).append(" = MEM").append(osz * 8).append("(0x")
                      .append(Long.toHexString(addr.getOffset())).append(");\n");
                else if (space.equals("register"))
                    sb.append("  ").append(out).append(" = ").append(o).append("R")
                      .append(osz * 8).append("(0x").append(Long.toHexString(addr.getOffset())).append(");\n");
                else
                    sb.append("  ").append(out).append(" = ").append(o)
                      .append(unsignedExpr(addr, osz)).append("; /* load ").append(space).append(" */\n");
                return;
            }
            case PcodeOp.STORE: {
                long spaceId = op.getInput(0).getOffset();
                AddressSpace sp = currentProgram.getAddressFactory().getAddressSpace((int) spaceId);
                String space = sp == null ? "?" : sp.getName();
                Varnode addr = op.getInput(1), val = op.getInput(2);
                if (space.equals("ram")) {
                    String a = addr.isConstant() ? "0x" + Long.toHexString(addr.getOffset())
                        : "(uint32_t)(" + unsignedExpr(addr, 4) + ")";
                    sb.append("  MEMW").append(val.getSize() * 8).append("(").append(a).append(", ")
                      .append(unsignedExpr(val, val.getSize())).append(");\n");
                }
                else if (space.equals("register"))
                    sb.append("  R").append(val.getSize() * 8).append("(0x")
                      .append(Long.toHexString(addr.getOffset())).append(") = ")
                      .append(unsignedExpr(val, val.getSize())).append(";\n");
                else
                    sb.append("  /* store into ").append(space).append(" ignored */\n");
                return;
            }
            case PcodeOp.BRANCH:
            case PcodeOp.CBRANCH:
                emitControlFlow2(op, sb);
                return;
            case PcodeOp.CALL:
                sb.append(String.format("  fn_%06x();\n", op.getInput(0).getOffset()));
                return;
            case PcodeOp.CALLIND:
                sb.append("  call_near((uint16_t)(").append(unsignedExpr(op.getInput(0), 2)).append("));\n");
                return;
            case PcodeOp.RETURN:
                sb.append("  return;\n");
                return;
            case PcodeOp.CALLOTHER: {
                int id = (int) op.getInput(0).getOffset();
                String name = currentProgram.getLanguage().getUserDefinedOpName(id);
                if ("segment".equals(name)) {
                    sb.append("  ").append(out).append(" = (uint32_t)(")
                      .append(unsignedExpr(op.getInput(1), 2)).append(") * 16u + (uint32_t)(")
                      .append(unsignedExpr(op.getInput(2), 2)).append(");\n");
                }
                else if ("in".equals(name)) {
                    sb.append("  ").append(out).append(" = port_in((uint16_t)(")
                      .append(unsignedExpr(op.getInput(1), 2)).append("));\n");
                }
                else if ("out".equals(name)) {
                    // OUT is lifted as out(port, value); the string form OUTSB/OUTSW as
                    // out(value, port).  The port is the constant (OUT imm8,...) or the
                    // register operand; the value is the other one (AL/AX for OUT DX,AL,
                    // a LOAD temporary for OUTSB).  A size test is wrong: OUT 0x43,AL has
                    // a one-byte port and used to be emitted as port_out(AL, 0x43), so the
                    // game's PIT divisor was never programmed.
                    Varnode a = op.getInput(1), b = op.getInput(2);
                    boolean aReg = a.getAddress().getAddressSpace().getType() == AddressSpace.TYPE_REGISTER;
                    boolean bReg = b.getAddress().getAddressSpace().getType() == AddressSpace.TYPE_REGISTER;
                    Varnode port, value;
                    if (a.isConstant()) { port = a; value = b; }
                    else if (b.isConstant()) { port = b; value = a; }
                    else if (aReg && !bReg) { port = a; value = b; }
                    else if (bReg && !aReg) { port = b; value = a; }
                    else { port = a; value = b; }      /* OUT DX,AL / OUT DX,AX */
                    sb.append("  port_out((uint16_t)(").append(unsignedExpr(port, 2))
                      .append("), (uint8_t)(").append(unsignedExpr(value, 1)).append("));\n");
                }
                else if ("swi".equals(name)) {
                    sb.append("  /* swi handled at INT */\n");
                }
                else {
                    unsupported.add(name);
                    sb.append("  /* callother ").append(name).append(" */\n");
                }
                return;
            }
            case PcodeOp.INT_ADD:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" + ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_SUB:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" - ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_AND:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" & ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_OR:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" | ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_XOR:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" ^ ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_MULT:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append("(uint64_t)").append(unsignedExpr(op.getInput(0), osz)).append(" * ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_DIV:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" / div_guard(")
                  .append(unsignedExpr(op.getInput(1), osz)).append(");\n");
                return;
            case PcodeOp.INT_SDIV:
                // the destination cast in `o` binds tighter than /, so without the
                // parentheses the numerator is converted to unsigned and the signed
                // divide comes out as an unsigned one: FUN_0000_60ba divides a negative
                // steering velocity by 9, and the result (0x1C71C6BC instead of -96)
                // made the player ship jump 115 pixels in a single frame
                sb.append("  ").append(out).append(" = ").append(o).append("(")
                  .append(signedExpr(op.getInput(0), osz)).append(" / div_guard(")
                  .append(signedExpr(op.getInput(1), osz)).append("));\n");
                return;
            case PcodeOp.INT_REM:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" % div_guard(")
                  .append(unsignedExpr(op.getInput(1), osz)).append(");\n");
                return;
            case PcodeOp.INT_SREM:
                // same precedence trap as INT_SDIV: the remainder of a signed divide
                // has to be computed on the signed operands
                sb.append("  ").append(out).append(" = ").append(o).append("(")
                  .append(signedExpr(op.getInput(0), osz)).append(" % div_guard(")
                  .append(signedExpr(op.getInput(1), osz)).append("));\n");
                return;
            case PcodeOp.INT_LEFT:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append("(uint64_t)").append(unsignedExpr(op.getInput(0), osz)).append(" << ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_RIGHT:
                // Ghidra derives the (unchanged) code segment of a near call or jump
                // from the segment part of the return address, (inst_next >> 4) & 0xF000.
                // In the imported image that is 0; the program runs at g_cs.
                if (op.getInput(0).isConstant() && op.getInput(0).getOffset() == curEnd
                    && op.getInput(1).isConstant() && op.getInput(1).getOffset() == 4) {
                    sb.append("  ").append(out).append(" = (uint32_t)g_cs;\n");
                    return;
                }
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(unsignedExpr(op.getInput(0), osz)).append(" >> ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(";\n");
                return;
            case PcodeOp.INT_SRIGHT:
                // the destination cast in `o` binds tighter than >>, so without the
                // parentheses the shift would be done on the unsigned 16-bit value
                // (SAR would come out as SHR; it decides the sign of joystick deltas)
                sb.append("  ").append(out).append(" = ").append(o).append("(")
                  .append(signedExpr(op.getInput(0), osz)).append(" >> ")
                  .append(unsignedExpr(op.getInput(1), osz)).append(");\n");
                return;
            case PcodeOp.INT_NEGATE:
                sb.append("  ").append(out).append(" = ").append(o).append("~")
                  .append(unsignedExpr(op.getInput(0), osz)).append(";\n");
                return;
            case PcodeOp.INT_2COMP:
                sb.append("  ").append(out).append(" = ").append(o).append("(uint").append(osz * 8)
                  .append("_t)0 - ").append(unsignedExpr(op.getInput(0), osz)).append(";\n");
                return;
            case PcodeOp.INT_ZEXT:
                sb.append("  ").append(out).append(" = ").append(unsignedExpr(op.getInput(0), op.getInput(0).getSize())).append(";\n");
                return;
            case PcodeOp.INT_SEXT:
                sb.append("  ").append(out).append(" = ").append(o)
                  .append(signedExpr(op.getInput(0), op.getInput(0).getSize())).append(";\n");
                return;
            case PcodeOp.INT_EQUAL:
            case PcodeOp.INT_NOTEQUAL:
            case PcodeOp.INT_LESS:
            case PcodeOp.INT_LESSEQUAL:
            case PcodeOp.INT_SLESS:
            case PcodeOp.INT_SLESSEQUAL: {
                String op1 = unsignedExpr(op.getInput(0), op.getInput(0).getSize());
                String op2 = unsignedExpr(op.getInput(1), op.getInput(1).getSize());
                String sign = null;
                switch (op.getOpcode()) {
                    case PcodeOp.INT_EQUAL: sign = "=="; break;
                    case PcodeOp.INT_NOTEQUAL: sign = "!="; break;
                    case PcodeOp.INT_LESS: sign = "<"; break;
                    case PcodeOp.INT_LESSEQUAL: sign = "<="; break;
                    case PcodeOp.INT_SLESS: sign = "<"; break;
                    case PcodeOp.INT_SLESSEQUAL: sign = "<="; break;
                }
                boolean signed = op.getOpcode() == PcodeOp.INT_SLESS || op.getOpcode() == PcodeOp.INT_SLESSEQUAL;
                if (signed) {
                    int sz = Math.max(op.getInput(0).getSize(), op.getInput(1).getSize());
                    op1 = signedExpr(op.getInput(0), sz);
                    op2 = signedExpr(op.getInput(1), sz);
                }
                sb.append("  ").append(out).append(" = ").append(o).append("(")
                  .append(op1).append(' ').append(sign).append(' ').append(op2).append(");\n");
                return;
            }
            case PcodeOp.BOOL_NEGATE:
                sb.append("  ").append(out).append(" = ").append(o).append("!")
                  .append(cond(op.getInput(0))).append(";\n");
                return;
            case PcodeOp.BOOL_AND:
                sb.append("  ").append(out).append(" = ").append(o).append(cond(op.getInput(0)))
                  .append(" && ").append(cond(op.getInput(1))).append(";\n");
                return;
            case PcodeOp.BOOL_OR:
                sb.append("  ").append(out).append(" = ").append(o).append(cond(op.getInput(0)))
                  .append(" || ").append(cond(op.getInput(1))).append(";\n");
                return;
            case PcodeOp.BOOL_XOR:
                sb.append("  ").append(out).append(" = ").append(o).append(cond(op.getInput(0)))
                  .append(" != ").append(cond(op.getInput(1))).append(";\n");
                return;
            case PcodeOp.POPCOUNT:
                sb.append("  ").append(out).append(" = ").append(o).append("__builtin_popcount((uint32_t)")
                  .append(unsignedExpr(op.getInput(0), op.getInput(0).getSize())).append(");\n");
                return;
            case PcodeOp.SUBPIECE: {
                // the destination cast in `o` binds tighter than >>, so without the
                // parentheses the shift runs on the already truncated value: the high
                // half of every 16-bit MUL (DX) came out as 0, and with it the carry of
                // the level scroll's y*320 (CRTC start address, oracle diff at frame 21)
                int sz = op.getInput(0).getSize();
                long shift = op.getInput(1).getOffset() * 8;
                sb.append("  ").append(out).append(" = ").append(o)
                  .append("((uint64_t)").append(unsignedExpr(op.getInput(0), sz)).append(" >> ").append(shift).append(");\n");
                return;
            }
            case PcodeOp.INT_CARRY: {
                int sz = op.getInput(0).getSize();
                // the "o" cast binds tighter than ">", so the comparison has to be
                // parenthesised: without it CF was the *truncated* 8-bit sum compared
                // with 0xffff and every ADD/subtract reported "no carry"
                sb.append("  ").append(out).append(" = ").append(o).append("(((((uint64_t)")
                  .append(unsignedExpr(op.getInput(0), sz)).append(" + ")
                  .append(unsignedExpr(op.getInput(1), sz)).append(") > ")
                  .append(String.format("0x%xULL", sz >= 8 ? -1L : (1L << (sz * 8)) - 1))
                  .append(") ? 1 : 0));\n");
                return;
            }
            case PcodeOp.INT_SCARRY: {
                int sz = op.getInput(0).getSize();
                String t = sz == 1 ? "int8_t" : sz == 2 ? "int16_t" : "int32_t";
                String w = sz == 1 ? "int16_t" : sz == 2 ? "int32_t" : "int64_t";
                sb.append("  { ").append(w).append(" s = (").append(w).append(")(").append(t).append(")")
                  .append(unsignedExpr(op.getInput(0), sz)).append(" + (").append(w).append(")(").append(t).append(")")
                  .append(unsignedExpr(op.getInput(1), sz)).append("; ")
                  .append(out).append(" = (uint8_t)(s != (").append(t).append(")s); }\n");
                return;
            }
            case PcodeOp.INT_SBORROW: {
                int sz = op.getInput(0).getSize();
                String t = sz == 1 ? "int8_t" : sz == 2 ? "int16_t" : "int32_t";
                String w = sz == 1 ? "int16_t" : sz == 2 ? "int32_t" : "int64_t";
                sb.append("  { ").append(w).append(" s = (").append(w).append(")(").append(t).append(")")
                  .append(unsignedExpr(op.getInput(0), sz)).append(" - (").append(w).append(")(").append(t).append(")")
                  .append(unsignedExpr(op.getInput(1), sz)).append("; ")
                  .append(out).append(" = (uint8_t)(s != (").append(t).append(")s); }\n");
                return;
            }
            default:
                unsupported.add(op.getMnemonic());
                sb.append("  /* unsupported ").append(op.getMnemonic()).append(" */\n");
        }
    }

    void emitControlFlow2(PcodeOp op, StringBuilder sb) {
        long t = op.getInput(0).getOffset();
        if (!funcAddrs.contains(t)) {
            if (op.getOpcode() == PcodeOp.BRANCH) {
                sb.append("  jump_out(0x").append(Long.toHexString(t)).append(");\n  return;\n");
            }
            else {
                sb.append("  if (").append(cond(op.getInput(1))).append(") { jump_out(0x")
                  .append(Long.toHexString(t)).append("); return; }\n");
            }
            return;
        }
        if (op.getOpcode() == PcodeOp.BRANCH) {
            sb.append(gotoTo(t));
        }
        else {
            sb.append("  if (").append(cond(op.getInput(1))).append(") goto L_")
              .append(String.format("%06x", t)).append(";\n");
        }
    }

    String gotoTo(long target) {
        return String.format("  goto L_%06x;\n", target);
    }
}
