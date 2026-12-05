// Print the code units in an address range and the function body that contains it.
// Usage: -postScript DumpCode.java <lo> <hi>   (hex, inclusive)
// A diagnostic for the translation model: it answers "what does Ghidra think is here",
// which is the first question when an emitted body stops in the middle of real code.
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.*;
import ghidra.program.model.mem.MemoryBlock;

public class DumpCode extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        long lo = Long.parseLong(a[0], 16);
        long hi = Long.parseLong(a[1], 16);
        Listing listing = currentProgram.getListing();
        println(String.format("code units 0x%x..0x%x:", lo, hi));
        Address p = toAddr(lo);
        while (p.getOffset() <= hi) {
            CodeUnit cu = listing.getCodeUnitContaining(p);
            if (cu == null) {
                println(String.format("  %08x  (no code unit)", p.getOffset()));
                p = p.add(1);
                continue;
            }
            long start = cu.getMinAddress().getOffset();
            String kind = cu instanceof Instruction ? "INS " : (cu instanceof Data ? "DATA" : "??? ");
            String text;
            try {
                text = cu.toString();
            } catch (Exception e) {
                text = "<?>";
            }
            println(String.format("  %08x %s len=%d %s%s", start, kind, cu.getLength(), text,
                    start < p.getOffset() ? "   <-- STRADDLES 0x" + Long.toHexString(p.getOffset()) : ""));
            p = cu.getMaxAddress().add(1);
        }
        Function f = getFunctionContaining(toAddr(lo));
        if (f != null) {
            println("function " + f.getName() + " body " + f.getBody().getMinAddress() + ".."
                    + f.getBody().getMaxAddress() + " (" + f.getBody().getNumAddresses() + " bytes)");
            println("  body ranges: " + f.getBody());
        } else {
            println("no function contains 0x" + Long.toHexString(lo));
        }
        MemoryBlock b = currentProgram.getMemory().getBlock(toAddr(lo));
        println("block " + b.getName() + " " + b.getStart() + ".." + b.getEnd()
                + " exec=" + b.isExecute() + " init=" + b.isInitialized());
    }
}
