// Tubular: collect the evidence needed to name a function.
//
// One line per function with everything that hints at its job: I/O ports, software
// interrupts (with AH), referenced strings and globals, notable constants and the
// call-graph neighbourhood.  This is the input for docs/annotations.csv.
//
// Output: arg 0 = report file.
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Data;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.listing.Parameter;
import ghidra.program.model.scalar.Scalar;
import ghidra.program.model.symbol.Reference;
import java.io.File;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;

public class Evidence extends GhidraScript {

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File out = new File(a.length > 0 ? a[0] : "re/model/evidence.txt");
        out.getParentFile().mkdirs();
        try (PrintWriter w = new PrintWriter(out, "UTF-8")) {
            for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
                List<Instruction> insns = new ArrayList<>();
                for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true))
                    insns.add(i);

                Set<String> ports = new LinkedHashSet<>();
                Set<String> ints = new LinkedHashSet<>();
                Set<String> strings = new LinkedHashSet<>();
                Set<String> globals = new LinkedHashSet<>();
                Set<String> consts = new LinkedHashSet<>();

                for (int k = 0; k < insns.size(); k++) {
                    Instruction i = insns.get(k);
                    String m = i.getMnemonicString().toUpperCase();
                    if (m.equals("IN") || m.equals("OUT")) {
                        Object[] ops = m.equals("IN") ? i.getOpObjects(0) : i.getOpObjects(0);
                        for (Object o : ops)
                            if (o instanceof Scalar) ports.add(hex(((Scalar) o).getUnsignedValue(), 4));
                    }
                    if (m.equals("INT")) {
                        Object[] ops = i.getOpObjects(0);
                        long v = -1;
                        if (ops.length == 1 && ops[0] instanceof Scalar) v = ((Scalar) ops[0]).getUnsignedValue();
                        int ah = immediateReg(insns, k, "AH");
                        ints.add(hex(v, 2) + (ah >= 0 ? "/ah" + hex(ah, 2) : ""));
                    }
                    for (Reference r : i.getReferencesFrom()) {
                        Address to = r.getToAddress();
                        if (to == null) continue;
                        Data d = getDataAt(to);
                        Object value = d == null ? null : d.getValue();
                        if (value instanceof String) {
                            String s = (String) value;
                            if (s.length() > 28) s = s.substring(0, 28) + "...";
                            strings.add(quote(s));
                        }
                        else if (to.getOffset() >= 0xffd0) {
                            globals.add(hexAddr(to.getOffset()));
                        }
                    }
                    for (Object o : i.getOpObjects(0)) immediate(o, consts);
                    for (Object o : i.getOpObjects(1)) immediate(o, consts);
                }

                StringBuilder sig = new StringBuilder();
                for (Parameter p : f.getParameters())
                    sig.append(p.getDataType().getName()).append(' ').append(p.getName()).append(',');

                StringBuilder callers = new StringBuilder();
                for (Reference r : getReferencesTo(f.getEntryPoint())) {
                    Function c = getFunctionContaining(r.getFromAddress());
                    if (c != null && callers.indexOf(c.getName()) < 0)
                        callers.append(callers.length() > 0 ? " " : "").append(c.getName());
                }
                StringBuilder callees = new StringBuilder();
                for (Function c : f.getCalledFunctions(monitor))
                    if (callees.indexOf(c.getName()) < 0)
                        callees.append(callees.length() > 0 ? " " : "").append(c.getName());

                w.printf("%06x %-22s %4d ins %3d B | ret=%s | ports=%s | int=%s | str=%s | glob=%s | const=%s | in=[%s] out=[%s]%n",
                    f.getEntryPoint().getOffset(), f.getName(), insns.size(),
                    f.getBody().getNumAddresses(), f.getReturnType().getName(),
                    join(ports, 6), join(ints, 6), join(strings, 4), join(globals, 8), join(consts, 10),
                    callers, callees);
            }
        }
        println("Evidence -> " + out.getAbsolutePath());
    }

    static void immediate(Object o, Set<String> out) {
        if (!(o instanceof Scalar)) return;
        long v = ((Scalar) o).getUnsignedValue();
        if (v <= 8 || v >= 0xffff) return;
        out.add(hex(v, 4));
    }

    static int immediateReg(List<Instruction> insns, int index, String reg) {
        for (int k = index - 1; k >= 0 && k >= index - 6; k--) {
            Instruction i = insns.get(k);
            if (!i.getMnemonicString().equalsIgnoreCase("MOV")) continue;
            Object[] dst = i.getOpObjects(0);
            if (dst.length != 1) continue;
            String d = dst[0] instanceof ghidra.program.model.lang.Register
                ? ((ghidra.program.model.lang.Register) dst[0]).getName() : dst[0].toString();
            if (!d.equalsIgnoreCase(reg)) continue;
            Object[] src = i.getOpObjects(1);
            if (src.length == 1 && src[0] instanceof Scalar)
                return (int) ((Scalar) src[0]).getUnsignedValue();
        }
        return -1;
    }

    static String hex(long v, int digits) {
        return String.format("%0" + digits + "x", v);
    }

    static String hexAddr(long v) {
        return String.format("%05x", v);
    }

    static String quote(String s) {
        return "\"" + s.replace("\n", "\\n") + "\"";
    }

    static String join(Set<String> set, int max) {
        StringBuilder b = new StringBuilder();
        int n = 0;
        for (String s : set) {
            if (n++ >= max) { b.append(",.."); break; }
            if (b.length() > 0) b.append(',');
            b.append(s);
        }
        return b.toString();
    }
}
