// Slipstream: the p-code shapes a 32-bit C emitter has to cover.
//
// Reports, over the whole program and over the functions only:
//   * every p-code opcode used, with a count
//   * every address space id/name used by LOAD/STORE (and how the value is spelled)
//   * every register varnode used (offset, size, Ghidra name) - the runtime's g_regs map
//   * every CALLOTHER name with the sizes of its inputs
//   * every FLOAT_* / x87 op with the varnodes it reads and writes
//   * the INT instruction shapes (p-code + operand)
//
//   arg0 = output directory
//
//@category Slipstream
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.AddressSpace;
import ghidra.program.model.lang.Register;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.pcode.PcodeOp;
import ghidra.program.model.pcode.Varnode;
import java.io.File;
import java.io.PrintWriter;
import java.util.Map;
import java.util.TreeMap;

public class PcodeSurvey32 extends GhidraScript {

    String v(Varnode n) {
        if (n == null) return "null";
        AddressSpace sp = n.getAddress().getAddressSpace();
        String name = sp.getName();
        if (sp.getType() == AddressSpace.TYPE_REGISTER) {
            Register r = currentProgram.getRegister(n);
            name = "reg(" + (r == null ? "?" : r.getName()) + ")";
        }
        return name + ":0x" + Long.toHexString(n.getOffset()) + ":" + n.getSize();
    }

    static boolean isFloatOp(String m) {
        return m.startsWith("FLOAT_") || m.equals("INT2FLOAT") || m.equals("FLOAT2FLOAT")
            || m.equals("TRUNC") || m.equals("CEIL") || m.equals("FLOOR") || m.equals("ROUND");
    }

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File dir = new File(a.length > 0 ? a[0] : "re/pcode32");
        dir.mkdirs();

        Map<String, Integer> ops = new TreeMap<>();
        Map<String, Integer> opsInFunctions = new TreeMap<>();
        Map<String, String> spaces = new TreeMap<>();
        Map<String, String> regs = new TreeMap<>();
        Map<String, Integer> callother = new TreeMap<>();
        Map<String, String> floatShapes = new TreeMap<>();
        Map<String, String> intShapes = new TreeMap<>();
        StringBuilder floatSites = new StringBuilder();
        StringBuilder intSites = new StringBuilder();
        Map<String, Map<Integer, Integer>> sizes = new TreeMap<>();   // space -> size -> count
        Map<String, Integer> copyShapes = new TreeMap<>();
        Map<String, Integer> returnShapes = new TreeMap<>();
        Map<String, Integer> useropSites = new TreeMap<>();           // name -> sites dumped
        StringBuilder useropDump = new StringBuilder();

        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true)) {
                for (PcodeOp op : i.getPcode()) {
                    String m = op.getMnemonic();
                    ops.merge(m, 1, Integer::sum);
                    opsInFunctions.merge(m, 1, Integer::sum);
                    int oc = op.getOpcode();
                    if (oc == PcodeOp.LOAD || oc == PcodeOp.STORE) {
                        long id = op.getInput(0).getOffset();
                        AddressSpace sp = currentProgram.getAddressFactory().getAddressSpace((int) id);
                        spaces.put(String.format("%d", id), sp == null ? "?" : sp.getName());
                    }
                    if (oc == PcodeOp.CALLOTHER) {
                        int id = (int) op.getInput(0).getOffset();
                        String name = currentProgram.getLanguage().getUserDefinedOpName(id);
                        callother.merge(name, 1, Integer::sum);
                    }
                    for (Varnode n : all(op)) {
                        AddressSpace sp = n.getAddress().getAddressSpace();
                        sizes.computeIfAbsent(sp.getName(), k -> new TreeMap<>())
                             .merge(n.getSize(), 1, Integer::sum);
                        if (sp.getType() != AddressSpace.TYPE_REGISTER) continue;
                        Register r = currentProgram.getRegister(n);
                        String key = String.format("0x%03x:%d", n.getOffset(), n.getSize());
                        regs.put(key, r == null ? "?" : r.getName());
                    }
                    if (oc == PcodeOp.COPY && op.getOutput() != null
                        && op.getOutput().getAddress().getAddressSpace().getName().equals("ram"))
                        copyShapes.merge("COPY->ram " + op.getOutput().getSize(), 1, Integer::sum);
                    if (oc == PcodeOp.RETURN)
                        returnShapes.merge(op.getNumInputs() + " input(s)", 1, Integer::sum);
                    if (oc == PcodeOp.CALLOTHER) {
                        int id = (int) op.getInput(0).getOffset();
                        String name = currentProgram.getLanguage().getUserDefinedOpName(id);
                        int seen = useropSites.getOrDefault(name, 0);
                        if (seen < 3) {
                            useropSites.put(name, seen + 1);
                            useropDump.append(String.format("%s  %-30s %s%n", name, i.toString(),
                                f.getName()));
                            for (PcodeOp p : i.getPcode())
                                useropDump.append(String.format("      %-14s out=%-26s in=[%s]%n",
                                    p.getMnemonic(), v(p.getOutput()), inputs(p)));
                        }
                    }
                    if (isFloatOp(m)) {
                        floatShapes.put(m + " " + shape(op), m);
                        floatSites.append(String.format("%-22s %s  %s%n", m, i.getAddress(), shape(op)));
                    }
                }
                if (i.getMnemonicString().toUpperCase().equals("INT")) {
                    long vec = i.getScalar(0) == null ? -1 : i.getScalar(0).getUnsignedValue();
                    intSites.append(String.format("INT 0x%-2x %s  %s  pcode:", vec, i.getAddress(),
                        f.getName()));
                    for (PcodeOp op : i.getPcode())
                        intSites.append("\n      ").append(op.getMnemonic()).append(" out=")
                            .append(v(op.getOutput())).append(" in=[");
                    intSites.append('\n');
                    intShapes.put("INT " + i.getPcode().length + " ops", "x");
                }
            }
        }
        // the same shapes over the whole listing, so code outside functions is covered too
        for (Instruction i : currentProgram.getListing().getInstructions(true)) {
            for (PcodeOp op : i.getPcode()) {
                if (!isFloatOp(op.getMnemonic())) continue;
                floatShapes.put(op.getMnemonic() + " " + shape(op), op.getMnemonic());
            }
        }

        try (PrintWriter w = new PrintWriter(new File(dir, "ops.txt"), "UTF-8")) {
            w.println("opcode                     all   in-functions");
            java.util.Set<String> keys = new java.util.TreeSet<>(ops.keySet());
            keys.addAll(opsInFunctions.keySet());
            for (String k : keys)
                w.println(String.format("%-24s %6d %10d", k, ops.getOrDefault(k, 0),
                    opsInFunctions.getOrDefault(k, 0)));
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "spaces.txt"), "UTF-8")) {
            for (var e : spaces.entrySet()) w.println(e.getKey() + " = " + e.getValue());
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "registers.txt"), "UTF-8")) {
            for (var e : regs.entrySet()) w.println(e.getKey() + " = " + e.getValue());
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "callother.txt"), "UTF-8")) {
            for (var e : callother.entrySet()) w.println(String.format("%-14s %5d", e.getKey(), e.getValue()));
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "float-shapes.txt"), "UTF-8")) {
            for (String s : new java.util.TreeSet<>(floatShapes.keySet())) w.println(s);
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "float-sites.txt"), "UTF-8")) {
            w.print(floatSites);
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "int-sites.txt"), "UTF-8")) {
            w.print(intSites);
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "sizes.txt"), "UTF-8")) {
            for (var e : sizes.entrySet()) {
                w.println(e.getKey() + ":");
                for (var s : e.getValue().entrySet())
                    w.println(String.format("  size %-2d  %7d", s.getKey(), s.getValue()));
            }
            w.println();
            for (var e : copyShapes.entrySet()) w.println(String.format("%-24s %6d", e.getKey(), e.getValue()));
            w.println();
            for (var e : returnShapes.entrySet()) w.println(String.format("RETURN %-20s %6d", e.getKey(), e.getValue()));
        }
        try (PrintWriter w = new PrintWriter(new File(dir, "callother-sites.txt"), "UTF-8")) {
            w.print(useropDump);
        }
        println("PcodeSurvey32 -> " + dir.getAbsolutePath());
    }

    String inputs(PcodeOp op) {
        StringBuilder b = new StringBuilder();
        for (Varnode n : op.getInputs()) b.append(v(n)).append(' ');
        return b.toString();
    }

    static java.util.List<Varnode> all(PcodeOp op) {
        java.util.List<Varnode> l = new java.util.ArrayList<>();
        if (op.getOutput() != null) l.add(op.getOutput());
        for (Varnode n : op.getInputs()) l.add(n);
        return l;
    }

    String shape(PcodeOp op) {
        StringBuilder b = new StringBuilder();
        b.append("out=").append(v(op.getOutput())).append(" in=[");
        for (Varnode n : op.getInputs()) b.append(v(n)).append(' ');
        return b.append(']').toString();
    }
}
