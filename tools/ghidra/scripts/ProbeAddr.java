// Diagnostic: for each address argument, print whether the listing decodes an instruction
// there, which code unit covers it and which function bodies (non-contiguous ones included)
// contain it; first, one line per memory block with its execute/initialised flags.
//
// The two facts EmitC32 needs when a computed call finds nothing to enter: at 0x5BC81
// (an entry of the 3-byte jump table at 0x5BBD9 + 3*i) the answer was "no instruction,
// unit = ?? E9h, inside FUN_0005bc2a's body 0x5BC81..0x5BC85" - a body shorter than its
// own address set, which is what fillCodeHoles() repairs.
//
// Run it the guarded way, like every other Ghidra script here:
//   powershell -ExecutionPolicy Bypass -File tools\ghidra\run-guarded.ps1 `
//       -Exe 'H:\Meine Programme\Ghidra\support\analyzeHeadless.bat' `
//       -ArgumentFile re\model\probe.args -LimitMB 6000
// with re\model\probe.args holding: <project dir>, <project>, -scriptPath,
// tools\ghidra\scripts, -process, slipstrm.img, -noanalysis, -postScript, ProbeAddr.java,
// then the addresses.
// @category slipstream

import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.FunctionManager;
import ghidra.program.model.listing.Instruction;

public class ProbeAddr extends GhidraScript {
    @Override
    public void run() throws Exception {
        FunctionManager fm = currentProgram.getFunctionManager();
        for (ghidra.program.model.mem.MemoryBlock b : currentProgram.getMemory().getBlocks()) {
            boolean hasFn = false;
            for (Function f : fm.getFunctions(true))
                if (b.contains(f.getEntryPoint())) { hasFn = true; break; }
            println(String.format("BLOCK %s %s-%s size=%d x=%s w=%s init=%s fn=%s",
                    b.getName(), b.getStart(), b.getEnd(), b.getSize(),
                    b.isExecute(), b.isWrite(), b.isInitialized(), hasFn));
        }
        for (String s : getScriptArgs()) {
            long off = Long.decode(s);
            Address ad = currentProgram.getAddressFactory().getDefaultAddressSpace().getAddress(off);
            Instruction i = currentProgram.getListing().getInstructionAt(ad);
            println(String.format("== 0x%x  insn=%s", off,
                    i == null ? "null" : (i.getAddress() + " " + i.toString())));
            println("   unit: " + currentProgram.getListing().getCodeUnitContaining(ad));
            Function at = fm.getFunctionAt(ad);
            println("   at: " + (at == null ? "null" : at.getName()));
            for (Function f : fm.getFunctions(true)) {
                if (f.getBody().contains(ad))
                    println(String.format("   BODY %s entry=0x%x body=%s",
                            f.getName(), f.getEntryPoint().getOffset(), f.getBody()));
            }
        }
    }
}
