// Slipstream: inventory of what a 32-bit code emitter has to handle.
//
// Walks the analysis once and reports, per function and for the program:
//   * x87 (FLOAT_* p-code, fpu register varnodes, mnemonic starting with F)
//   * INT instructions per vector (with the enclosing function)
//   * CALLIND / CALLOTHER / BRANCHIND (indirect calls, computed jumps, jump tables)
//   * instructions that belong to no function, grouped into contiguous runs
//
// Outputs a summary plus the per-function and per-site tables the emitter port needs.
//
//   arg0 = output directory
//
//@category Slipstream
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.address.AddressSpace;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.listing.InstructionIterator;
import ghidra.program.model.mem.MemoryBlock;
import ghidra.program.model.pcode.PcodeOp;
import ghidra.program.model.pcode.Varnode;
import ghidra.program.model.symbol.Reference;
import ghidra.program.model.symbol.ReferenceIterator;
import java.io.File;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.TreeSet;

public class Survey32 extends GhidraScript {

    static final String[] FLOAT_OPS = {
        "FLOAT_ADD", "FLOAT_SUB", "FLOAT_MULT", "FLOAT_DIV", "FLOAT_NEG", "FLOAT_ABS",
        "FLOAT_SQRT", "FLOAT_CEIL", "FLOAT_FLOOR", "FLOAT_ROUND", "FLOAT_NAN",
        "INT2FLOAT", "FLOAT2FLOAT", "TRUNC"
    };

    static boolean isFloatOp(String m) {
        for (String f : FLOAT_OPS) if (f.equals(m)) return true;
        return false;
    }

    static boolean isX87Insn(Instruction i) {
        String m = i.getMnemonicString().toUpperCase();
        // every x86 mnemonic that starts with F is an x87 instruction (FPU/WAIT)
        return m.length() > 1 && m.charAt(0) == 'F' && !m.startsWith("FNENI");
    }

    static boolean touchesFpu(PcodeOp op) {
        List<Varnode> all = new ArrayList<>();
        if (op.getOutput() != null) all.add(op.getOutput());
        for (Varnode v : op.getInputs()) all.add(v);
        for (Varnode v : all) {
            AddressSpace sp = v.getAddress().getAddressSpace();
            if (sp.getType() == AddressSpace.TYPE_REGISTER && v.getOffset() >= 0x2800 && v.getOffset() < 0x3000)
                return true;
        }
        return false;
    }

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File dir = new File(a.length > 0 ? a[0] : "re/survey");
        dir.mkdirs();

        // ---- one pass over the whole listing --------------------------------------
        Map<Long, Integer> totals = new TreeMap<>();
        List<Instruction> all = new ArrayList<>();
        InstructionIterator it = currentProgram.getListing().getInstructions(true);
        while (it.hasNext()) all.add(it.next());

        // references into an address (for the orphan classification)
        Map<Long, Integer> refCount = new TreeMap<>();
        Map<Long, String> refKind = new TreeMap<>();
        ReferenceIterator ri = currentProgram.getReferenceManager()
                .getReferenceIterator(currentProgram.getMemory().getMinAddress());
        while (ri.hasNext()) {
            Reference r = ri.next();
            Address to = r.getToAddress();
            if (to == null) continue;
            long o = to.getOffset();
            refCount.merge(o, 1, Integer::sum);
            refKind.putIfAbsent(o, r.getReferenceType().getName());
        }

        // ---- per function ----------------------------------------------------------
        Map<Long, int[]> perFunction = new LinkedHashMap<>();   // addr -> [insns,x87,float,ints,callind,branchind,callother]
        Map<String, Integer> callotherNames = new TreeMap<>();
        Map<Integer, Integer> intVectors = new TreeMap<>();
        List<String> intSites = new ArrayList<>();
        List<String> indirectSites = new ArrayList<>();
        List<String> floatFunctions = new ArrayList<>();

        int fpuVarnodeInsns = 0;

        for (Instruction i : all) {
            Function f = currentProgram.getFunctionManager().getFunctionContaining(i.getAddress());
            long fa = f == null ? -1 : f.getEntryPoint().getOffset();
            if (fa >= 0) perFunction.putIfAbsent(fa, new int[7]);
            int[] c = fa >= 0 ? perFunction.get(fa) : null;
            if (c != null) c[0]++;

            boolean x87 = isX87Insn(i);
            boolean fl = false, fpuv = false, hasInt = false, ci = false, bi = false, co = false;
            for (PcodeOp op : i.getPcode()) {
                String m = op.getMnemonic();
                if (isFloatOp(m)) fl = true;
                if (touchesFpu(op)) fpuv = true;
                switch (op.getOpcode()) {
                    case PcodeOp.CALLIND: ci = true; break;
                    case PcodeOp.BRANCHIND: bi = true; break;
                    case PcodeOp.CALLOTHER: co = true; break;
                    default: break;
                }
                if (op.getOpcode() == PcodeOp.CALLOTHER) {
                    int id = (int) op.getInput(0).getOffset();
                    String name = currentProgram.getLanguage().getUserDefinedOpName(id);
                    callotherNames.merge(name, 1, Integer::sum);
                    indirectSites.add(String.format("CALLOTHER %-10s %s  %s", name,
                        i.getAddress(), f == null ? "<no function>" : f.getName()));
                }
            }
            if (fpuv) fpuVarnodeInsns++;
            if (c != null) {
                if (x87 || fl) c[1]++;
                if (fl) c[2]++;
            }
            if (i.getMnemonicString().toUpperCase().equals("INT")) {
                hasInt = true;
                long vec = i.getScalar(0) == null ? -1 : i.getScalar(0).getUnsignedValue();
                intVectors.merge((int) vec, 1, Integer::sum);
                intSites.add(String.format("INT %-4s %s  %s", "0x" + Long.toHexString(vec),
                    i.getAddress(), f == null ? "<no function>" : f.getName()));
                if (c != null) c[3]++;
            }
            if (ci) {
                if (c != null) c[4]++;
                StringBuilder t = new StringBuilder();
                for (PcodeOp op : i.getPcode())
                    if (op.getOpcode() == PcodeOp.CALLIND) {
                        Varnode v = op.getInput(0);
                        t.append(v.isConstant() ? String.format("0x%x(const)", v.getOffset())
                            : v.getAddress().getAddressSpace().getName() + ":" + Long.toHexString(v.getOffset())
                              + ":" + v.getSize());
                    }
                indirectSites.add(String.format("CALLIND   %-28s %s  %s", t, i.getAddress(),
                    f == null ? "<no function>" : f.getName()));
            }
            if (bi) {
                if (c != null) c[5]++;
                String target = "?";
                StringBuilder refs = new StringBuilder();
                for (Reference r : i.getReferencesFrom())
                    refs.append(r.getReferenceType().getName()).append("->").append(r.getToAddress()).append(' ');
                for (PcodeOp op : i.getPcode())
                    if (op.getOpcode() == PcodeOp.BRANCHIND) {
                        Varnode v = op.getInput(0);
                        target = v.isConstant() ? String.format("0x%x(const)", v.getOffset())
                            : v.getAddress().getAddressSpace().getName() + ":" + Long.toHexString(v.getOffset())
                              + ":" + v.getSize();
                    }
                indirectSites.add(String.format("BRANCHIND %-28s %s  %s  refs[%s]", target,
                    i.getAddress(), f == null ? "<no function>" : f.getName(), refs));
            }
        }

        // ---- instructions outside every function ------------------------------------
        List<long[]> runs = new ArrayList<>();   // start, end (inclusive), insns
        List<String> runDetail = new ArrayList<>();
        long runStart = -1, runEnd = -1, runInsns = 0;
        String prevEnd = null;
        for (Instruction i : all) {
            boolean orphan = currentProgram.getFunctionManager().getFunctionContaining(i.getAddress()) == null;
            long ia = i.getAddress().getOffset();
            if (orphan) {
                if (runStart < 0 || ia > runEnd + 1) {
                    if (runStart >= 0) runs.add(new long[] { runStart, runEnd, runInsns });
                    runStart = ia; runInsns = 0;
                }
                runEnd = i.getMaxAddress().getOffset();
                runInsns++;
            }
            else if (runStart >= 0) {
                runs.add(new long[] { runStart, runEnd, runInsns });
                runStart = -1;
            }
        }
        if (runStart >= 0) runs.add(new long[] { runStart, runEnd, runInsns });

        long orphanBytes = 0;
        StringBuilder orphanTable = new StringBuilder();
        StringBuilder orphanBig = new StringBuilder();
        for (long[] r : runs) {
            long size = r[1] - r[0] + 1;
            orphanBytes += size;
            int refs = 0;
            String kind = "";
            for (long x = r[0]; x <= r[1]; x++) {
                Integer n = refCount.get(x);
                if (n != null) { refs += n; if (kind.isEmpty()) kind = refKind.get(x); }
            }
            MemoryBlock blk = currentProgram.getMemory().getBlock(toAddr(r[0]));
            String blkName = blk == null ? "?" : blk.getName();
            // what the run does: mnemonics of the last instruction and whether it calls INT
            Instruction first = currentProgram.getListing().getInstructionAt(toAddr(r[0]));
            Instruction last = currentProgram.getListing().getInstructionContaining(toAddr(r[1]));
            String firstM = first == null ? "?" : first.getMnemonicString();
            String lastM = last == null ? "?" : last.getMnemonicString();
            orphanTable.append(String.format("%06x..%06x %7d bytes %5d insns %-6s first=%-8s last=%-8s refs=%d%s\n",
                r[0], r[1], size, r[2], blkName, firstM, lastM, refs,
                kind.isEmpty() ? "" : " (" + kind + ")"));
            if (size >= 64)
                orphanBig.append(String.format("%06x..%06x %7d bytes %5d insns %-6s first=%-8s last=%-8s refs=%d%s\n",
                    r[0], r[1], size, r[2], blkName, firstM, lastM, refs,
                    kind.isEmpty() ? "" : " (" + kind + ")"));
        }

        // ---- what the orphan runs are made of --------------------------------------
        Map<String, Integer> orphanMnemonics = new TreeMap<>();
        int orphanX87 = 0, orphanInt = 0, orphanInd = 0;
        for (Instruction i : all) {
            if (currentProgram.getFunctionManager().getFunctionContaining(i.getAddress()) != null) continue;
            orphanMnemonics.merge(i.getMnemonicString().toUpperCase(), 1, Integer::sum);
            if (isX87Insn(i)) orphanX87++;
            if (i.getMnemonicString().toUpperCase().equals("INT")) orphanInt++;
            for (PcodeOp op : i.getPcode())
                if (op.getOpcode() == PcodeOp.BRANCHIND || op.getOpcode() == PcodeOp.CALLIND) { orphanInd++; break; }
        }

        // ---- write it out -----------------------------------------------------------
        try (PrintWriter w = new PrintWriter(new File(dir, "functions.csv"), "UTF-8")) {
            w.println("addr,name,size,insns,x87insns,floatpc,ints,callind,branchind");
            for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
                long e = f.getEntryPoint().getOffset();
                int[] c = perFunction.get(e);
                if (c == null) c = new int[7];
                w.println(String.format("0x%06x,%s,%d,%d,%d,%d,%d,%d,%d", e, f.getName(),
                    f.getBody().getNumAddresses(), c[0], c[1], c[2], c[3], c[4], c[5]));
            }
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "int-sites.txt"), "UTF-8")) {
            for (String s : intSites) w.println(s);
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "indirect-sites.txt"), "UTF-8")) {
            for (String s : indirectSites) w.println(s);
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "orphans.txt"), "UTF-8")) {
            w.print(orphanTable);
        }

        int fns = 0, fnsWithInsns = 0, x87fns = 0, floatfns = 0, intfns = 0, indfns = 0, jtFns = 0;
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            fns++;
            int[] c = perFunction.get(f.getEntryPoint().getOffset());
            if (c == null) continue;
            if (c[0] > 0) fnsWithInsns++;
            if (c[1] > 0) x87fns++;
            if (c[2] > 0) floatfns++;
            if (c[3] > 0) intfns++;
            if (c[4] > 0 || c[5] > 0) indfns++;
            if (c[5] > 0) jtFns++;
        }

        StringBuilder s = new StringBuilder();
        s.append("# Survey32 ").append(currentProgram.getName()).append('\n');
        s.append(String.format("instructions total        : %d%n", all.size()));
        s.append(String.format("functions                 : %d (%d with instructions)%n", fns, fnsWithInsns));
        s.append(String.format("functions with x87        : %d%n", x87fns));
        s.append(String.format("functions with FLOAT pcode: %d%n", floatfns));
        s.append(String.format("functions with INT        : %d%n", intfns));
        s.append(String.format("functions with indirect   : %d (%d with a computed jump)%n", indfns, jtFns));
        s.append(String.format("instructions touching fpu registers: %d%n", fpuVarnodeInsns));
        s.append('\n');
        s.append("INT vectors:\n");
        for (var e : intVectors.entrySet())
            s.append(String.format("  int 0x%-3x %5d%n", e.getKey(), e.getValue()));
        s.append('\n');
        s.append("CALLOTHER ops:\n");
        for (var e : callotherNames.entrySet())
            s.append(String.format("  %-14s %5d%n", e.getKey(), e.getValue()));
        s.append('\n');
        s.append(String.format("orphan instruction bytes : %d in %d runs%n", orphanBytes, runs.size()));
        s.append(String.format("orphan instructions      : x87 %d, INT %d, indirect %d%n",
            orphanX87, orphanInt, orphanInd));
        s.append("orphan mnemonics (top 30):\n");
        List<Map.Entry<String, Integer>> top = new ArrayList<>(orphanMnemonics.entrySet());
        top.sort((x, y) -> y.getValue() - x.getValue());
        for (int k = 0; k < Math.min(30, top.size()); k++)
            s.append(String.format("  %-10s %5d%n", top.get(k).getKey(), top.get(k).getValue()));
        s.append("\nlargest orphan runs:\n").append(orphanBig);
        try (PrintWriter w = new PrintWriter(new File(dir, "survey.txt"), "UTF-8")) {
            w.print(s);
        }
        println(s.toString());
        println("Survey32 -> " + dir.getAbsolutePath());
    }
}
