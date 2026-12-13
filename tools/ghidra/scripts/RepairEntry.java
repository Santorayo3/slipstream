// Clears whatever the analysis decoded over a code entry and decodes from it - the interactive form
// of what extra32.txt + EmitC32.java do for the translation.  It exists so a body can be read in the
// analysis project without re-running the pipeline.
//
//   postScript RepairEntry.java <clearFrom> <entry> <clearThrough>
//
// <entry> is where decoding starts; [clearFrom, clearThrough] is first removed from the listing and
// from every other function's body.  An entry usually sits one byte past a data field the linear
// sweep decoded as instructions, and the sweep meanwhile absorbed that data into a neighbouring
// function's body - which is what makes the decompiler fail with
// "Instruction at ... overlaps instruction at ..." when a caller of the new entry is read.
// @category slipstream

import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.listing.Function;

public class RepairEntry extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        if (args.length != 3) {
            println("usage: RepairEntry.java <clearFrom> <entry> <clearThrough>");
            return;
        }

        Address from = toAddr(args[0]);
        Address entry = toAddr(args[1]);
        Address through = toAddr(args[2]);
        AddressSet range = new AddressSet(from, through);

        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            if (f.getEntryPoint().equals(entry)) continue;
            if (!f.getBody().intersects(range)) continue;

            AddressSet trimmed = f.getBody().subtract(range);
            f.setBody(trimmed);
            println("REPAIRED: " + f.getName() + "@" + f.getEntryPoint() + " body now " +
                    trimmed.getNumAddresses() + " bytes");
        }

        clearListing(range);
        boolean ok = disassemble(entry);
        Function existing = getFunctionAt(entry);
        if (existing == null) existing = createFunction(entry, null);

        println("REPAIRED: " + entry + " cleared " + from + ".." + through + ", disassembled=" + ok +
                ", function " + (existing != null ? existing.getName() : "none"));
    }
}
