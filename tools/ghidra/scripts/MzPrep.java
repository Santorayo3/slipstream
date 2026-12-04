// Tubular Worlds: prepare a freshly imported MZ image for analysis.
//
// The image is the DOS load module based at 0, so real-mode linear addresses
// (segment*16 + offset) are the program's own addresses.  This script
//   1. splits the flat image into CODE and DATA (DGROUP) blocks and adds the stack,
//   2. creates the entry function,
//   3. pins the segment registers over the code (DS -> DGROUP, SS -> stack) so the
//      decompiler folds every data access to its linear address,
//   4. turns the MZ relocation entries into references to the data segment,
//   5. tunes the analyzers for a 16-bit real-mode DOS program.
//
// Runs as a PRE script: the program is imported but not analysed yet.
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.framework.options.Options;
import ghidra.program.model.address.Address;
import ghidra.program.model.address.AddressRange;
import ghidra.program.model.address.AddressSet;
import ghidra.program.model.address.AddressSetView;
import ghidra.program.model.lang.Register;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.mem.Memory;
import ghidra.program.model.mem.MemoryBlock;
import java.io.File;
import java.io.PrintWriter;
import java.math.BigInteger;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;

public class MzPrep extends GhidraScript {

    // Ghidra 12.2 x86:LE:16:Real Mode analyzer options that matter for 16-bit DOS code.
    static final String[][] OPT_BOOL = {
        { "Decompiler Parameter ID", "true" },                       // signatures from call sites
        { "Decompiler Parameter ID.Commit Void Return Values", "true" },
        // Off: the 16-bit spec declares the return as a DX:AX join, and committing that
        // as a 4-byte type makes the decompiler fail on every caller ("Joined varnode
        // does not match size of record"); this program returns in AX only.
        { "Decompiler Parameter ID.Commit Data Types", "false" },
        { "Aggressive Instruction Finder", "true" },                 // code nothing points at
        { "Data Reference.Create Address Tables", "true" },          // switch jump tables
        { "Reference.Create Address Tables", "true" },
        { "Data Reference.Switch Table References", "true" },
        { "Reference.Switch Table References", "true" },
        // Off: this program keeps all of its pointers near (16-bit DGROUP offsets),
        // so a stored value is not a linear address; typing the data as "pointer to
        // whatever value&0xfff0 points at" only produces PTR_DAT_... noise.
        { "Data Reference.References to Pointers", "false" },
        { "Reference.References to Pointers", "false" },
        { "x86 Constant Reference Analyzer.Stored Value Pointer analysis", "false" },
        { "x86 Constant Reference Analyzer.Function parameter/return Pointer analysis", "false" },
        { "Function Start Search", "true" },
        { "Shared Return Calls", "true" },
        { "Stack", "true" },
        { "Stack.Create Local Variables", "true" },
        { "Non-Returning Functions - Discovered", "true" },
        { "Segmented X86 Calling Conventions", "true" },
        { "X86 Function Callee Purge", "true" },
        // Off: near pointers are 16-bit offsets, so a scalar operand is not a
        // linear address and treating it as one invents references inside the code.
        { "Scalar Operand References", "false" },
        { "Disassemble Entry Points.Respect Execute Flag", "true" },
        { "Data Reference.Respect Execute Flag", "true" },
        { "Reference.Respect Execute Flag", "true" },
    };

    static final String[][] OPT_INT = {
        { "Decompiler Parameter ID.Analysis Decompiler Timeout (sec)", "600" },
        { "Call Convention ID.Analysis Decompiler Timeout (sec)", "300" },
        { "Decompiler Switch Analysis.Analysis Decompiler Timeout (sec)", "300" },
    };

    static final String[][] OPT_LONG = {
        // Only addresses at or above the data segment can be pointers; everything
        // below is either code or a near-pointer offset.
        { "x86 Constant Reference Analyzer.Min absolute reference", "65536" },
    };

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File layoutFile = new File(a[0]);
        File report = new File(a.length > 1 ? a[1] : "re/mz-prep-report.txt");
        boolean preDisasm = a.length < 3 || !a[2].equals("nodisasm");

        Map<String, String> L = new HashMap<>();
        List<long[]> relocs = new ArrayList<>();
        for (String line : Files.readAllLines(layoutFile.toPath())) {
            int p = line.indexOf('=');
            if (p <= 0) continue;
            String k = line.substring(0, p), v = line.substring(p + 1);
            if (k.equals("reloc")) {
                String[] t = v.split(",");
                relocs.add(new long[] { Long.decode(t[0]), Long.decode(t[1]) });
            }
            else L.put(k, v);
        }

        long entry = Long.decode(L.get("entry"));
        long dgroup = Long.decode(L.get("dgroup"));
        long codeEnd = Long.decode(L.get("code_end"));
        long stack = Long.decode(L.get("stack"));
        long sp = Long.decode(L.get("sp"));
        int uniform = Integer.parseInt(L.get("uniform"));
        long imageEnd = Long.decode(L.get("image_end"));
        long ss = Long.decode(L.get("ss"));

        report.getParentFile().mkdirs();
        try (PrintWriter log = new PrintWriter(report, "UTF-8")) {
            log.println("program: " + currentProgram.getName());
            log.println("language: " + currentProgram.getLanguageID());
            log.println("compilerSpec: " + currentProgram.getCompilerSpec().getCompilerSpecID());
            log.println("entry: 0x" + Long.toHexString(entry));
            log.println("dgroup: 0x" + Long.toHexString(dgroup) + " (0x" + Long.toHexString(dgroup * 16) + ")");
            log.println("code end: 0x" + Long.toHexString(codeEnd));
            log.println("image end: 0x" + Long.toHexString(imageEnd));
            log.println("stack: 0x" + Long.toHexString(stack) + " sp=0x" + Long.toHexString(sp));

            Memory mem = currentProgram.getMemory();
            if (uniform == 1 && codeEnd > 0 && codeEnd < imageEnd) {
                MemoryBlock all = mem.getBlock(toAddr(0));
                if (all != null && all.getEnd().getOffset() >= imageEnd - 1) {
                    mem.split(all, toAddr(codeEnd));
                    MemoryBlock code = mem.getBlock(toAddr(0));
                    MemoryBlock data = mem.getBlock(toAddr(codeEnd));
                    code.setName("CODE");
                    data.setName("DATA");
                }
            }
            long stackTop = stack + sp;
            if (mem.getBlock(toAddr(stack)) == null)
                mem.createUninitializedBlock("STACK", toAddr(stack), stackTop - stack, false);

            // Execution permissions drive the analyzers: nothing may turn the data
            // segment into code (its bytes happily disassemble into address tables).
            for (MemoryBlock b : mem.getBlocks()) {
                String n = b.getName();
                b.setRead(true);
                b.setWrite(n.equals("DATA") || n.equals("STACK"));
                b.setExecute(n.equals("CODE"));
            }

            for (MemoryBlock b : mem.getBlocks())
                log.println("block " + b.getName() + " " + b.getStart() + ".." + b.getEnd()
                    + " size " + b.getSize() + " init " + b.isInitialized());

            // segment context: DS is DGROUP over the whole program, SS is the stack
            // segment.  Both are set for the code range so the decompiler knows them
            // before it has followed a single instruction.
            Register ds = currentProgram.getRegister("DS");
            Register ssr = currentProgram.getRegister("SS");
            Address codeStart = toAddr(0);
            Address codeLast = toAddr(codeEnd > 0 ? codeEnd - 1 : imageEnd - 1);
            currentProgram.getProgramContext().setValue(ds, codeStart, codeLast, BigInteger.valueOf(dgroup));
            currentProgram.getProgramContext().setValue(ssr, codeStart, codeLast, BigInteger.valueOf(ss));
            log.println("DS pinned to 0x" + Long.toHexString(dgroup) + ", SS to 0x" + Long.toHexString(ss));

            // entry function
            Address entryAddr = toAddr(entry);
            if (getInstructionAt(entryAddr) == null) disassemble(entryAddr);
            if (getFunctionAt(entryAddr) == null) createFunction(entryAddr, "entry");
            log.println("entry function: " + (getFunctionAt(entryAddr) == null ? "FAILED" : "ok"));

            // Recursive descent stops at code nobody reaches directly (interrupt handlers,
            // computed jumps) and at long runs of identical instructions, which leaves the
            // instruction stream broken.  A function whose body is cut short silently loses
            // its epilogue (POP/ RET), so the whole CODE block is disassembled up front,
            // before the analyzers compute any function body.
            long restInsns = 0;
            AddressSetView undef = currentProgram.getListing().getUndefinedRanges(
                new AddressSet(toAddr(0), toAddr((codeEnd > 0 ? codeEnd : imageEnd) - 1)), true, monitor);
            for (AddressRange r : undef.getAddressRanges()) {
                if (!preDisasm) break;
                Address addr = r.getMinAddress();
                while (addr != null && addr.compareTo(r.getMaxAddress()) <= 0) {
                    if (disassemble(addr)) {
                        restInsns++;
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
            log.println("disassembled remaining code: " + restInsns + " instructions");

            // Each relocation marks a word that holds a segment value.  Point it at
            // the data segment so the operand is visible as a data reference.
            int ptrs = 0;
            for (long[] r : relocs) {
                Address site = toAddr(r[0]);
                if (!mem.contains(site) || getInstructionAt(site) != null) continue;
                try {
                    createData(site, new ghidra.program.model.data.PointerDataType(
                        new ghidra.program.model.data.WordDataType()));
                    ptrs++;
                }
                catch (Exception e) {
                    // operand bytes are already defined by the instruction - fine
                }
            }
            log.println("relocation sites: " + relocs.size() + " (data pointers created: " + ptrs + ")");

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
        println("MzPrep: layout applied, report -> " + report.getAbsolutePath());
    }
}
