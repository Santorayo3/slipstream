// Disassemble a raw driver blob that the binary loader imported as data.
//
// A loaded SOS sound driver (the per-card body inside HMIDRV.386) has no header a loader
// can read: it is a flat 32-bit image entered at offset 0, whose first instruction is a
// jump into its dispatch code.  Ghidra imports the block as data and the analysis finds
// no code, so this script disassembles from the entry following flow, then decodes the
// rest of the block so the tables between routines show up too.
//
// Args: 0 = entry offset inside the block (hex with 0x, or decimal; default: block start)
//@category ICFTD
import ghidra.app.cmd.disassemble.DisassembleCommand;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.mem.MemoryBlock;

public class DisasmBlob extends GhidraScript {

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        MemoryBlock block = currentProgram.getMemory().getBlocks()[0];
        Address start = block.getStart();
        if (a.length > 0 && !a[0].isEmpty()) {
            long off = a[0].startsWith("0x") ? Long.parseLong(a[0].substring(2), 16)
                                             : Long.parseLong(a[0]);
            start = start.add(off);
        }
        Address end = block.getEnd();
        println(String.format("DisasmBlob: block %s..%s, entry %s", block.getStart(), end, start));

        // the entry, following every branch
        new DisassembleCommand(start, null, true).applyTo(currentProgram, monitor);
        // and the rest of the block, so data tables between routines decode as well
        new DisassembleCommand(new AddressSet(block.getStart(), end), null, false)
            .applyTo(currentProgram, monitor);
    }
}
