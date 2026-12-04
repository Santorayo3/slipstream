// Slipstream: dump the complete p-code of an address range, one line per op, with the
// register names of every varnode.  Used to design the emitter's x87 and INT handling.
//
//   arg0 = start address, arg1 = end address (inclusive), both hex
//
//@category Slipstream
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSpace;
import ghidra.program.model.lang.Register;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.pcode.PcodeOp;
import ghidra.program.model.pcode.Varnode;

public class DumpInsn32 extends GhidraScript {

    String v(Varnode n) {
        if (n == null) return "null";
        AddressSpace sp = n.getAddress().getAddressSpace();
        String name = sp.getName();
        if (sp.getType() == AddressSpace.TYPE_REGISTER) {
            Register r = currentProgram.getRegister(n);
            name = r == null ? "reg?" : r.getName();
        }
        if (sp.getName().equals("const")) return String.format("0x%x", n.getOffset());
        return name + ":0x" + Long.toHexString(n.getOffset()) + ":" + n.getSize();
    }

    @Override
    public void run() throws Exception {
        long start = Long.decode(getScriptArgs()[0]);
        long end = Long.decode(getScriptArgs()[1]);
        Instruction i = currentProgram.getListing().getInstructionAt(toAddr(start));
        while (i != null && i.getAddress().getOffset() <= end) {
            Function f = currentProgram.getFunctionManager().getFunctionContaining(i.getAddress());
            println(String.format("%s  %-28s %s", i.getAddress(), i.toString(),
                f == null ? "(orphan)" : f.getName()));
            for (PcodeOp op : i.getPcode())
                println(String.format("      %-14s out=%-26s in=[%s]", op.getMnemonic(),
                    v(op.getOutput()), join(op)));
            i = currentProgram.getListing().getInstructionAfter(i.getAddress());
        }
    }

    String join(PcodeOp op) {
        StringBuilder b = new StringBuilder();
        for (Varnode n : op.getInputs()) b.append(v(n)).append(' ');
        return b.toString();
    }
}
