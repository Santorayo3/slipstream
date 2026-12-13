// Prints the instruction and function containing each address, plus the body of a function.
//   postScript ProbeInsn.java 0x4adf5 0x4adfa ...
// @category slipstream

import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;

public class ProbeInsn extends GhidraScript {
    @Override
    public void run() throws Exception {
        for (String s : getScriptArgs()) {
            Address a = toAddr(s);
            Instruction i = currentProgram.getListing().getInstructionContaining(a);
            Function f = currentProgram.getFunctionManager().getFunctionContaining(a);
            println("PROBE " + a +
                    " instruction=" + (i == null ? "none" : i.getAddress() + " len=" + i.getLength() + " [" + i + "]") +
                    " function=" + (f == null ? "none" : f.getName() + "@" + f.getEntryPoint() +
                        " bodyBytes=" + f.getBody().getNumAddresses()));
        }
    }
}
