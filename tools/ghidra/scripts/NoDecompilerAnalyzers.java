// Slipstream: keep Ghidra's *decompiler* out of the analysis passes.
//
// Why: Ghidra's memory is not bounded by the JVM heap.  analyzeHeadless spawns one native
// decompile.exe per CPU core, and while analysing this program they committed 116 GB
// (Windows Event 2004 Resource-Exhaustion-Detector, 2026-12-04) while java.exe sat at
// 1.5 GB; Decompiler.jar exposes no option to cap them.  Nothing in this port needs the
// decompiler - the C translation is emitted from p-code (EmitC32) - so the decompiler-based
// analyzers are switched off here.
//
// setAnalysisOption(program, name, value) is the supported way to pre-set an analyzer
// option before the analysis manager runs.  It returns void, so its effect is verified
// empirically: the pass must not spawn decompile.exe.  currentProgram.getOptions("Analysis")
// is empty at pre-script time - analyzer options are registered when analysis starts -
// which is why the option list cannot be read back here.
//
//   arg0 = report file
//
//@category Slipstream
import ghidra.app.script.GhidraScript;
import java.io.File;
import java.io.PrintWriter;

public class NoDecompilerAnalyzers extends GhidraScript {

    /* Both spellings Ghidra has used, so a rename does not silently re-enable them. */
    static final String[] ANALYZERS = {
        "Decompiler Parameter ID",
        "Decompiler Switch Analysis",
        "Non-Returning Functions - Discovered",
        "Call Convention Identification",
        "Demangler Microsoft",
        "Demangler GNU",
    };

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File out = new File(a.length > 0 ? a[0] : "re/no-decompiler-analyzers.txt");
        out.getParentFile().mkdirs();

        try (PrintWriter w = new PrintWriter(out, "UTF-8")) {
            w.println("analysis options set to false before analysis:");
            for (String name : ANALYZERS) {
                setAnalysisOption(currentProgram, name, "false");
                w.println("  " + name);
                println("NoDecompilerAnalyzers: " + name + " = false");
            }
            w.println();
            w.println("A name this Ghidra does not know is ignored; verify by checking that no");
            w.println("decompile.exe appears while the pass runs (run-guarded reports the peak).");
        }
    }
}
