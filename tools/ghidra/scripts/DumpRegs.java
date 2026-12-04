//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.lang.Register;
public class DumpRegs extends GhidraScript {
    @Override public void run() throws Exception {
        for (Register r : currentProgram.getLanguage().getRegisters())
            println(String.format("%-10s off=0x%03x size=%d", r.getName(), r.getAddress().getOffset(), r.getMinimumByteSize()));
    }
}
