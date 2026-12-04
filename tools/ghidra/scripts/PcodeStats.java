// Tubular: inventory of the p-code operations used by the program (for the C emitter).
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.pcode.PcodeOp;
import java.io.File;
import java.io.PrintWriter;
import java.util.Map;
import java.util.TreeMap;

public class PcodeStats extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File out = new File(a.length > 0 ? a[0] : "re/pcode-stats.txt");
        Map<String, Integer> ops = new TreeMap<>();
        Map<String, Integer> callothers = new TreeMap<>();
        int insns = 0;
        for (Function f : currentProgram.getFunctionManager().getFunctions(true))
            for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true)) {
                insns++;
                for (PcodeOp op : i.getPcode()) {
                    String m = op.getMnemonic();
                    ops.merge(m, 1, Integer::sum);
                    if (op.getOpcode() == PcodeOp.CALLOTHER) {
                        int id = (int) op.getInput(0).getOffset();
                        String name = currentProgram.getLanguage().getUserDefinedOpName(id);
                        callothers.merge(name, 1, Integer::sum);
                    }
                }
            }
        out.getParentFile().mkdirs();
        try (PrintWriter w = new PrintWriter(out, "UTF-8")) {
            w.println("instructions: " + insns);
            for (var e : ops.entrySet()) w.println(String.format("%-16s %d", e.getKey(), e.getValue()));
            w.println();
            w.println("callother:");
            for (var e : callothers.entrySet()) w.println(String.format("%-16s %d", e.getKey(), e.getValue()));
        }
        println("PcodeStats -> " + out.getAbsolutePath());
    }
}
