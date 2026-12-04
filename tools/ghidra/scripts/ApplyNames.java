// Tubular: apply docs/annotations.csv (address,name,note) to the database.
//
// Only functions are renamed here; the third column is documentation and is copied
// into the report so the reason for a name stays with the analysis.
//
// Output: arg 0 = report file.
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.listing.Function;
import ghidra.program.model.symbol.SourceType;
import java.io.File;
import java.io.PrintWriter;
import java.nio.file.Files;
import java.util.List;

public class ApplyNames extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File csv = new File(a.length > 0 ? a[0] : "docs/annotations.csv");
        File report = new File(a.length > 1 ? a[1] : "re/annotations-applied.txt");
        List<String> lines = Files.readAllLines(csv.toPath());
        int applied = 0, missing = 0;
        report.getParentFile().mkdirs();
        try (PrintWriter w = new PrintWriter(report, "UTF-8")) {
            for (String line : lines) {
                line = line.trim();
                if (line.isEmpty() || line.startsWith("#")) continue;
                String[] f = line.split(",", 3);
                long addr = Long.parseLong(f[0], 16);
                String name = f[1].trim();
                String note = f.length > 2 ? f[2].trim() : "";
                Function fn = getFunctionAt(toAddr(addr));
                if (fn == null) {
                    // the interrupt handlers are only referenced as immediate values, so
                    // the analyzers never made a function for them
                    try {
                        if (getInstructionAt(toAddr(addr)) == null) disassemble(toAddr(addr));
                        fn = createFunction(toAddr(addr), name);
                    }
                    catch (Exception e) {
                        fn = null;
                    }
                    if (fn != null) {
                        applied++;
                        w.println(String.format("%06x  %-18s -> %-22s  %s (created)", addr, "-", name, note));
                        continue;
                    }
                    missing++;
                    w.println(String.format("%06x  %-22s  MISSING", addr, name));
                    continue;
                }
                String old = fn.getName();
                fn.setName(name, SourceType.USER_DEFINED);
                applied++;
                w.println(String.format("%06x  %-18s -> %-22s  %s", addr, old, name, note));
            }
        }
        println("ApplyNames: " + applied + " applied, " + missing + " addresses without a function");
    }
}
