// Disassemble an address range that the analysis left as data (a routine reached only
// through an indirect table has no caller for the analyzer to follow), then print the
// instructions with their bytes and any branch target outside the range.
//
//   arg0 = start address, arg1 = end address (inclusive), both hex with 0x
//   arg2 = optional "block" to decode the whole range even where flow does not reach
//
//@category Slipstream
import ghidra.app.cmd.disassemble.DisassembleCommand;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.listing.Instruction;

public class DisasmRange extends GhidraScript {

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        long start = Long.decode(a[0]);
        long end = Long.decode(a[1]);
        boolean block = a.length > 2 && a[2].equalsIgnoreCase("block");

        Address from = toAddr(start);
        Address to = toAddr(end);
        // followFlow for the entry (so its branches decode), then sweep the rest as code
        new DisassembleCommand(from, new AddressSet(from, to), true).applyTo(currentProgram, monitor);
        if (block)
            new DisassembleCommand(new AddressSet(from, to), null, false)
                .applyTo(currentProgram, monitor);

        Instruction i = currentProgram.getListing().getInstructionAt(from);
        if (i == null) i = currentProgram.getListing().getInstructionAfter(from);
        StringBuilder bytes = new StringBuilder();
        while (i != null && i.getAddress().getOffset() <= end) {
            byte[] b = i.getBytes();
            bytes.setLength(0);
            for (byte v : b) bytes.append(String.format("%02x", v & 0xff));
            println(String.format("%s  %-14s %-40s ; %s", i.getAddress(), bytes, i.toString(),
                i.getFlowType().isJump() || i.getFlowType().isCall() ? "flow " + i.getFlows() : ""));
            i = currentProgram.getListing().getInstructionAfter(i.getAddress());
        }
    }
}
