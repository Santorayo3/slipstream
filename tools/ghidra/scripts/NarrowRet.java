// Tubular: give every function a 2-byte return.
//
// The 16-bit x86 compiler spec declares the return as AX (2 bytes) or DX:AX (4 bytes),
// so the parameter analyzer commits a 4-byte return for any function that happens to set
// DX - and from then on the decompiler fails on every caller with "Joined varnode does
// not match size of record".  This program returns values in AX only, so every wider
// return type is narrowed to undefined2 before the export.
//
// Output: arg 0 = report file (optional).
//@category Tubular
import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileOptions;
import ghidra.app.decompiler.DecompileResults;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.data.DataTypeManager;
import ghidra.program.model.listing.Function;
import ghidra.program.model.symbol.SourceType;
import java.io.File;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.List;

public class NarrowRet extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File report = new File(a.length > 0 ? a[0] : "re/narrow-returns.txt");
        DataTypeManager dtm = currentProgram.getDataTypeManager();

        List<Function> all = new ArrayList<>();
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) all.add(f);

        int changed = 0;
        report.getParentFile().mkdirs();
        try (PrintWriter w = new PrintWriter(report, "UTF-8")) {
            for (Function f : all) {
                if (f.getReturnType().getLength() > 2) {
                    w.println(String.format("%s  %-24s  %s -> undefined2", f.getEntryPoint(),
                        f.getName(), f.getReturnType().getName()));
                    f.setReturnType(dtm.getDataType("/undefined2"), SourceType.USER_DEFINED);
                    changed++;
                }
            }
        }
        println("NarrowRet: narrowed " + changed + " return types -> " + report.getAbsolutePath());

        // Verify the whole function set decompiles now.
        DecompileOptions opts = new DecompileOptions();
        opts.grabFromProgram(currentProgram);
        DecompInterface di = new DecompInterface();
        di.setOptions(opts);
        di.openProgram(currentProgram);
        int ok = 0, failed = 0;
        for (Function f : all) {
            boolean good = false;
            try {
                DecompileResults res = di.decompileFunction(f, 300, monitor);
                good = res != null && res.decompileCompleted() && res.getDecompiledFunction() != null;
            }
            catch (Throwable t) {
                good = false;
            }
            if (good) ok++;
            else { failed++; println("   failed: " + f.getEntryPoint() + " " + f.getName()); }
        }
        di.dispose();
        println("NarrowRet: " + ok + " decompile, " + failed + " failures");
    }
}
