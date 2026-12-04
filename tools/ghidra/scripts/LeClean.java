// Slipstream 5000: drop code that the analyzers invented inside data.
//
// The aggressive instruction finder scans the whole address space and does not honour
// the execute permission of a memory block, so it turns the linker's loader/record
// section and the data object into thousands of bogus functions (and hundreds of KB of
// decompiler output).  Run this on the analysed program, then export.
//
//   analyzeHeadless ... -process slipstrm.img -postScript LeClean.java -noanalysis
//@category Slipstream
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.FunctionIterator;
import ghidra.program.model.mem.MemoryBlock;
import java.io.PrintWriter;

public class LeClean extends GhidraScript {

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        PrintWriter log = a.length > 0 ? new PrintWriter(a[0], "UTF-8") : null;
        try {
            long removedFns = 0, cleared = 0;
            for (MemoryBlock b : currentProgram.getMemory().getBlocks()) {
                if (b.isExecute()) continue;
                String n = b.getName();
                if (!n.equals("LOADER") && !n.equals("GAP") && !n.equals("DATA")) continue;

                // functions whose entry lies in this block
                FunctionIterator it = currentProgram.getFunctionManager().getFunctions(
                    b.getStart(), true);
                while (it.hasNext()) {
                    Function f = it.next();
                    if (f.getEntryPoint().compareTo(b.getEnd()) > 0) break;
                    if (f.getEntryPoint().compareTo(b.getStart()) < 0) continue;
                    removeFunction(f);
                    removedFns++;
                }
                long n0 = currentProgram.getListing().getNumCodeUnits();
                currentProgram.getListing().clearCodeUnits(b.getStart(), b.getEnd(), false, monitor);
                cleared += n0 - currentProgram.getListing().getNumCodeUnits();
                if (log != null) log.println("cleared code in " + n + " " + b.getStart() + ".." + b.getEnd());
            }
            if (log != null) {
                log.println("removed functions: " + removedFns);
                log.println("removed code units: " + cleared);
            }
            println("LeClean: removed " + removedFns + " functions, " + cleared + " code units");
        }
        finally {
            if (log != null) log.close();
        }
    }
}
