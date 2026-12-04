// Tubular: disassemble the parts of the code block that the analyzers never reached.
//
// The recursive descent and the aggressive instruction finder only follow what they can
// reach, so interrupt handlers (installed by writing the IVT at run time) and code behind
// computed jumps stay undefined.  Everything inside the CODE block that is still undefined
// is real program text, so it is disassembled here; FixOrphans then turns the new
// instruction runs into functions.
//
// Output: arg 0 = report file (optional).
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressRange;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.address.AddressSetView;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.mem.MemoryBlock;
import java.io.File;
import java.io.PrintWriter;

public class DisassembleRest extends GhidraScript {

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File report = a.length > 0 ? new File(a[0]) : null;

        MemoryBlock code = currentProgram.getMemory().getBlock("CODE");
        if (code == null) {
            println("DisassembleRest: no CODE block, nothing to do");
            return;
        }

        AddressSetView undef = currentProgram.getListing().getUndefinedRanges(
            new AddressSet(code.getStart(), code.getEnd()), true, monitor);

        long ranges = 0, instructions = 0, skipped = 0;
        for (AddressRange r : undef.getAddressRanges()) {
            if (monitor.isCancelled()) return;
            ranges++;
            Address addr = r.getMinAddress();
            while (addr != null && addr.compareTo(r.getMaxAddress()) <= 0) {
                if (disassemble(addr)) {
                    instructions++;
                    Instruction insn = getInstructionAt(addr);
                    if (insn == null) break;
                    Address next = insn.getMaxAddress().add(1);
                    if (next.compareTo(addr) <= 0) break;
                    addr = next;
                }
                else {
                    skipped++;
                    addr = addr.add(1);
                }
            }
        }

        String msg = String.format("disassemble rest: %d ranges, %d instructions, %d bytes skipped",
            ranges, instructions, skipped);
        println("DisassembleRest: " + msg);
        if (report != null) {
            report.getParentFile().mkdirs();
            try (PrintWriter w = new PrintWriter(report, "UTF-8")) {
                w.println(msg);
            }
        }
    }
}
