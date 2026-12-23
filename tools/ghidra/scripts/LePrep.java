// Slipstream 5000: prepare a freshly imported LE image for analysis.
//
// The image is built by le-image.ps1: every LE object is placed at its e32_vbase, the
// pages are copied from the one offset in the file that satisfies all 17,665 fixups, and
// the fixups themselves are applied with the module load address set to 0.  The image is
// therefore the program as it is loaded, in the address space its own stored values use,
// so this script
//   1. splits the flat image at the object boundaries and marks code vs data,
//   2. disassembles the code objects completely (recursive descent alone cuts bodies),
//   3. creates the entry function at e32_startobj:e32_eip,
//   4. tunes the analyzers for a 32-bit Watcom flat-model DOS/4GW program.
//
// The page placement and the fixup application are self-verified by le-image.ps1 (a
// fixup record states the offset it expects at the location it patches); see
// tools/README.md.
//
// Runs as a PRE script: the program is imported but not analysed yet.
//@category Slipstream
import ghidra.app.script.GhidraScript;
import ghidra.framework.options.Options;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressRange;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.address.AddressSetView;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.mem.Memory;
import ghidra.program.model.mem.MemoryBlock;
import java.io.File;
import java.io.PrintWriter;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

public class LePrep extends GhidraScript {

    static final String[][] OPT_BOOL = {
        { "Decompiler Parameter ID", "true" },
        { "Decompiler Parameter ID.Commit Void Return Values", "true" },
        { "Decompiler Parameter ID.Commit Data Types", "true" },
        // On: the code object carries no table that says where its functions start, so
        // the scanner is what finds the unreached ones.  It ignores block permissions,
        // hence LeClean.java drops whatever it invents inside GAP/DATA afterwards.
        { "Aggressive Instruction Finder", "true" },
        { "Disassemble Entry Points.Respect Execute Flag", "true" },
        { "Data Reference.Create Address Tables", "true" },
        { "Reference.Create Address Tables", "true" },
        { "Data Reference.Switch Table References", "true" },
        { "Reference.Switch Table References", "true" },
        // The image is flat: a stored 32-bit value is a linear address, so pointer
        // analysis is wanted here (the opposite of the 16-bit pipeline).
        { "Data Reference.References to Pointers", "true" },
        { "Reference.References to Pointers", "true" },
        { "x86 Constant Reference Analyzer.Stored Value Pointer analysis", "true" },
        { "Function Start Search", "true" },
        { "Shared Return Calls", "true" },
        { "Stack", "true" },
        { "Stack.Create Local Variables", "true" },
        { "Non-Returning Functions - Discovered", "true" },
        { "X86 Function Callee Purge", "true" },
        { "Scalar Operand References", "true" },
    };

    static final String[][] OPT_INT = {
        { "Decompiler Parameter ID.Analysis Decompiler Timeout (sec)", "900" },
        { "Call Convention ID.Analysis Decompiler Timeout (sec)", "300" },
        { "Decompiler Switch Analysis.Analysis Decompiler Timeout (sec)", "300" },
    };

    static final String[][] OPT_LONG = {
        // Nothing below the first object can be a data pointer.
        { "x86 Constant Reference Analyzer.Min absolute reference", "65536" },
    };

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File layoutFile = new File(a[0]);
        File report = new File(a.length > 1 ? a[1] : "re/le-prep-report.txt");

        Map<String, String> L = new HashMap<>();
        List<long[]> objects = new ArrayList<>();   // base, vsize, flags
        for (String line : Files.readAllLines(layoutFile.toPath())) {
            int p = line.indexOf('=');
            if (p <= 0) continue;
            String k = line.substring(0, p), v = line.substring(p + 1);
            if (k.equals("object")) {
                Map<String, String> f = new HashMap<>();
                for (String kv : v.split(",")) {
                    int q = kv.indexOf('=');
                    if (q <= 0) continue;   // leading object number, e.g. "1"
                    f.put(kv.substring(0, q), kv.substring(q + 1));
                }
                objects.add(new long[] { Long.decode(f.get("base")), Long.decode(f.get("vsize")),
                    Long.decode(f.get("flags")) });
            }
            else L.put(k, v);
        }

        long entry = Long.decode(L.get("entry"));
        long entryEip = Long.decode(L.get("entry_eip"));
        long stack = Long.decode(L.get("stack"));
        long imageEnd = Long.decode(L.get("image_end"));
        int pageCount = Integer.parseInt(L.get("page_count"));

        report.getParentFile().mkdirs();
        try (PrintWriter log = new PrintWriter(report, "UTF-8")) {
            log.println("program: " + currentProgram.getName());
            log.println("language: " + currentProgram.getLanguageID());
            log.println("compilerSpec: " + currentProgram.getCompilerSpec().getCompilerSpecID());
            log.println("pages: " + pageCount + ", image end: 0x" + Long.toHexString(imageEnd));
            log.println("entry: 0x" + Long.toHexString(entry) + " (eip 0x" + Long.toHexString(entryEip) + ")");
            log.println("stack top: 0x" + Long.toHexString(stack));

            Memory mem = currentProgram.getMemory();

            // Split the imported blob at every object boundary so that code and data
            // get the right execute permission (the analyzers follow it).
            List<Long> cuts = new ArrayList<>();
            for (long[] o : objects) {
                long end = o[0] + o[1];
                if (o[0] > 0) cuts.add(o[0]);
                if (end < imageEnd) cuts.add(end);
            }
            cuts.sort(Long::compareTo);
            for (Long c : cuts) {
                MemoryBlock b = mem.getBlock(toAddr(c));
                if (b == null) continue;
                if (b.getStart().getOffset() == c) continue;   // already a boundary
                try {
                    mem.split(b, toAddr(c));
                }
                catch (Exception e) {
                    log.println("split at 0x" + Long.toHexString(c) + " failed: " + e.getMessage());
                }
            }

            // Permissions: executable only where an object says so (LE flag bit 2).
            for (MemoryBlock b : mem.getBlocks()) {
                long start = b.getStart().getOffset();
                long[] owner = null;
                for (long[] o : objects)
                    if (start >= o[0] && start < o[0] + o[1]) { owner = o; break; }
                boolean exec = owner != null && (owner[2] & 0x4) != 0;
                boolean data = owner != null && !exec;
                b.setRead(true);
                b.setWrite(data);
                b.setExecute(exec);
                b.setName(owner == null ? "GAP" : (exec ? "CODE" : "DATA"));
                log.println("block " + b.getName() + " " + b.getStart() + ".." + b.getEnd()
                    + " size " + b.getSize() + " exec " + exec);
            }

            // The entry function.
            Address entryAddr = toAddr(entry);
            if (getInstructionAt(entryAddr) == null) disassemble(entryAddr);
            if (getFunctionAt(entryAddr) == null) createFunction(entryAddr, "entry");
            log.println("entry function: " + (getFunctionAt(entryAddr) == null ? "FAILED" : "ok"));

            // Recursive descent stops at code nobody reaches directly (computed jumps,
            // interrupt handlers) and cuts function bodies short.  Disassemble the whole
            // executable area up front, before the analyzers compute function bodies.
            long insns = 0;
            for (long[] o : objects) {
                if ((o[2] & 0x4) == 0) continue;
                AddressSetView undef = currentProgram.getListing().getUndefinedRanges(
                    new AddressSet(toAddr(o[0]), toAddr(o[0] + o[1] - 1)), true, monitor);
                for (AddressRange r : undef.getAddressRanges()) {
                    Address addr = r.getMinAddress();
                    while (addr != null && addr.compareTo(r.getMaxAddress()) <= 0) {
                        if (disassemble(addr)) {
                            insns++;
                            Instruction insn = getInstructionAt(addr);
                            if (insn == null) break;
                            Address next = insn.getMaxAddress().add(1);
                            if (next.compareTo(addr) <= 0) break;
                            addr = next;
                        }
                        else {
                            addr = addr.add(1);
                        }
                    }
                }
            }
            log.println("disassembled remaining code: " + insns + " instructions");

            Options an = currentProgram.getOptions("Analyzers");
            for (String[] p : OPT_BOOL) {
                if (!an.contains(p[0])) { log.println("MISSING  " + p[0]); continue; }
                an.setBoolean(p[0], Boolean.parseBoolean(p[1]));
                log.println("SET      " + p[0] + " = " + p[1]);
            }
            for (String[] p : OPT_INT) {
                if (!an.contains(p[0])) { log.println("MISSING  " + p[0]); continue; }
                an.setInt(p[0], Integer.parseInt(p[1]));
                log.println("SET      " + p[0] + " = " + p[1]);
            }
            for (String[] p : OPT_LONG) {
                if (!an.contains(p[0])) { log.println("MISSING  " + p[0]); continue; }
                an.setLong(p[0], Long.parseLong(p[1]));
                log.println("SET      " + p[0] + " = " + p[1]);
            }
        }
        println("LePrep: layout applied, report -> " + report.getAbsolutePath());
    }
}
