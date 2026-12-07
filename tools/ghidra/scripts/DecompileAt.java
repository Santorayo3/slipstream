// Decompile the function containing each given address, straight to the log.
//
// The full DecompileAll export is a slow, fragile pass over every function; reading one
// body while chasing a constant or a rule does not need it.  Run it the guarded way like
// every other script here:
//
//   re\ghidra\decompile-at.args =
//       re\ghidra, slipstream, -scriptPath, tools\ghidra\scripts, -process, slipstrm.img,
//       -noanalysis, -postScript, DecompileAt.java, 0x51b0a, 0x51363, ...
//
//   powershell -ExecutionPolicy Bypass -File tools\ghidra\run-guarded.ps1 `
//       -Exe 'H:\Meine Programme\Ghidra\support\analyzeHeadless.bat' `
//       -ArgumentFile re\ghidra\decompile-at.args -LimitMB 6000 -LogFile <log>
//
// Each address resolves to its containing function (the body's entry is printed), so a
// mid-body address works too.  The decompiled text is prefixed with "DECOMP:" and the
// function with "FUNC:", both easy to pull out of the log.
// @category slipstream

import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileOptions;
import ghidra.app.decompiler.DecompileResults;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.FunctionManager;
import ghidra.util.task.ConsoleTaskMonitor;

public class DecompileAt extends GhidraScript {
    @Override
    public void run() throws Exception {
        FunctionManager fm = currentProgram.getFunctionManager();
        DecompInterface dec = new DecompInterface();
        DecompileOptions opts = new DecompileOptions();
        dec.setOptions(opts);
        dec.setSimplificationStyle("decompile");
        dec.openProgram(currentProgram);

        for (String s : getScriptArgs()) {
            long off = Long.decode(s);
            Address ad = currentProgram.getAddressFactory().getDefaultAddressSpace().getAddress(off);
            Function f = fm.getFunctionContaining(ad);
            if (f == null) {
                println("FUNC: none contains 0x" + Long.toHexString(off));
                continue;
            }
            println("FUNC: 0x" + Long.toHexString(f.getEntryPoint().getOffset()) + " "
                    + f.getName() + " (asked 0x" + Long.toHexString(off) + ")");
            DecompileResults r = dec.decompileFunction(f, 120, new ConsoleTaskMonitor());
            if (!r.decompileCompleted()) {
                println("DECOMP: failed - " + r.getErrorMessage());
                continue;
            }
            println("DECOMP: begin");
            for (String line : r.getDecompiledFunction().getC().split("\n")) println("DECOMP: " + line);
            println("DECOMP: end");
        }
        dec.dispose();
    }
}
