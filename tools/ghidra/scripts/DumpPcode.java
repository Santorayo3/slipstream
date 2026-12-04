//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.AddressSpace;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.pcode.PcodeOp;
import ghidra.program.model.pcode.Varnode;
public class DumpPcode extends GhidraScript {
    String v(Varnode n) {
        if (n == null) return "null";
        return n.getAddress().getAddressSpace().getName() + ":0x" + Long.toHexString(n.getOffset()) + ":" + n.getSize();
    }
    @Override public void run() throws Exception {
        long addr = Long.decode(getScriptArgs()[0]);
        int max = getScriptArgs().length > 1 ? Integer.parseInt(getScriptArgs()[1]) : 120;
        Function f = getFunctionAt(toAddr(addr));
        int n = 0;
        for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true)) {
            for (PcodeOp op : i.getPcode()) {
                StringBuilder b = new StringBuilder();
                b.append(i.getAddress()).append("  ").append(op.getMnemonic()).append(" out=").append(v(op.getOutput())).append(" in=[");
                for (Varnode in : op.getInputs()) b.append(v(in)).append(' ');
                b.append("]");
                println(b.toString());
                if (++n >= max) return;
            }
        }
    }
}
