// Slipstream: turn code entry points that the flow analysis cannot see into functions.
//
// The 16-bit ExtraEntries scans 16-bit words of a pointer table.  In the 32-bit program a
// code pointer is a 32-bit linear address, and it shows up in two places:
//
//   * inside a table of dwords in the image (a vtable, a dispatch table, the 128-entry
//     label table at 0x3f10c);
//   * as an immediate in the code itself - the Watcom runtime loads a callback address
//     with "MOV EAX,0x6a0b7" and calls it through the register, which is why the
//     aggressive instruction finder disassembled those bodies but never made functions
//     out of them.
//
// Both are collected here.  A candidate is only turned into a function when
//   - it is the start of an instruction (or decodes as one),
//   - no function already contains it, and
//   - it looks like a function start: it follows a RET/JMP/INT, follows alignment
//     padding (0x90/0xCC/0x00), or begins with the Watcom prologue byte sequence.
// That last test is what keeps immediates that are merely large numbers from cutting a
// live body in half.
//
//   arg0 = report file
//
//@category Slipstream
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.mem.MemoryBlock;
import ghidra.program.model.pcode.PcodeOp;
import ghidra.program.model.pcode.Varnode;
import ghidra.program.model.scalar.Scalar;
import java.io.File;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.List;
import java.util.TreeMap;
import java.util.TreeSet;

public class ExtraEntries32 extends GhidraScript {

    static final int MIN_IN_WINDOW = 4;  // code pointers needed to call the run a table
    // A hard cap on what one run may add.  The point of the cap is that a bad heuristic can
    // never again hand a thousand data blobs to the analyser/decompiler in one go; with the
    // plausibility test (a body has to end in a control transfer) doing the real filtering,
    // the cap is a backstop rather than the constraint.  600 was hit exactly, which meant
    // the tail of the address range never got a chance.
    static final int MAX_NEW = 2000;

    final List<long[]> codeRanges = new ArrayList<>();
    final TreeMap<Long, String> candidates = new TreeMap<>();   // address -> where it came from
    final TreeSet<Long> written = new TreeSet<>();              // patched at run time -> data

    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        File report = new File(args.length > 0 ? args[0] : "re/extra-entries32.txt");
        report.getParentFile().mkdirs();
        collectCodeRanges();
        scanTables();
        scanImmediates();
        collectWritten();
        int dropped = dropFunctionsOnWrittenData(report);

        TreeSet<Long> already = new TreeSet<>();
        TreeSet<Long> created = new TreeSet<>();
        TreeSet<Long> rejected = new TreeSet<>();
        long createdBytes = 0;

        if (dropped > 0)
            println("ExtraEntries32: dropped " + dropped + " function(s) that sit on patched data");

        try (PrintWriter w = new PrintWriter(report, "UTF-8")) {
            for (var e : candidates.entrySet()) {
                long off = e.getKey();
                if (currentProgram.getFunctionManager().getFunctionContaining(toAddr(off)) != null) {
                    already.add(off);
                    continue;
                }
                if (written.contains(off)) {
                    rejected.add(off);
                    w.println(String.format("0x%08x  rejected (written at run time: data)  %s", off, e.getValue()));
                    continue;
                }
                if (!looksLikeFunctionStart(off)) {
                    rejected.add(off);
                    w.println(String.format("0x%08x  rejected (not a function start)  %s", off, e.getValue()));
                    continue;
                }
                Function f = apply(off);
                if (f == null) {
                    rejected.add(off);
                    w.println(String.format("0x%08x  rejected (no plausible body)  %s", off, e.getValue()));
                    continue;
                }
                if (created.size() >= MAX_NEW) {
                    w.println(String.format("0x%08x  rejected (per-run cap of %d reached)", off, MAX_NEW));
                    rejected.add(off);
                    continue;
                }
                created.add(off);
                createdBytes += f.getBody().getNumAddresses();
                if (created.size() <= 400)
                    w.println(String.format("0x%08x  %s (%d bytes)  %s", off, f.getName(),
                        f.getBody().getNumAddresses(), e.getValue()));
            }

            // A function created here was never analysed, so its own call and jump targets
            // are still not functions: walk the transfer targets to a fixed point.  This is
            // what the recursive-descent analyzer would have done for it.
            for (int round = 1; round <= 32; round++) {
                TreeSet<Long> targets = transferTargets();
                if (targets.isEmpty()) break;
                int made = 0;
                for (long off : targets) {
                    if (created.size() >= MAX_NEW) break;
                    if (written.contains(off)) { rejected.add(off); continue; }
                    if (!looksLikeFunctionStart(off)) { rejected.add(off); continue; }
                    Function f = apply(off);
                    if (f == null) { rejected.add(off); continue; }
                    created.add(off);
                    createdBytes += f.getBody().getNumAddresses();
                    made++;
                    w.println(String.format("0x%08x  %s (%d bytes)  call target, round %d", off, f.getName(),
                        f.getBody().getNumAddresses(), round));
                }
                w.println(String.format("-- round %d: %d new of %d targets", round, made, targets.size()));
                if (made == 0) break;
            }

            w.println();
            w.println(String.format("candidates %d: created %d (%d bytes), already in a function %d, rejected %d",
                candidates.size(), created.size(), createdBytes, already.size(), rejected.size()));
        }
        println(String.format("ExtraEntries32: %d candidates -> %d created (%d bytes), %d already covered,"
            + " %d rejected -> %s", candidates.size(), created.size(), createdBytes,
            already.size(), rejected.size(), report.getAbsolutePath()));
    }

    void collectCodeRanges() {
        for (MemoryBlock b : currentProgram.getMemory().getBlocks()) {
            if (!b.isInitialized()) continue;
            if (b.getName().toUpperCase().contains("CODE"))
                codeRanges.add(new long[] { b.getStart().getOffset(), b.getEnd().getOffset() });
        }
    }

    boolean inCode(long v) {
        for (long[] r : codeRanges) if (v >= r[0] && v <= r[1]) return true;
        return false;
    }

    long dwordAt(long a) {
        try {
            return (getByte(toAddr(a)) & 0xffL) | ((getByte(toAddr(a + 1)) & 0xffL) << 8)
                | ((getByte(toAddr(a + 2)) & 0xffL) << 16) | ((getByte(toAddr(a + 3)) & 0xffL) << 24);
        }
        catch (Exception e) {
            return -1;
        }
    }

    /** 32-bit pointers in the code object itself and in the data blocks.
     *
     *  The scan is *unaligned*: the dispatcher tables are arrays of 6-byte records
     *  ("key byte, key byte, callback address"), so their pointers sit at offsets like
     *  0x79496 that a four-byte stride never visits.  Reading a block into memory first
     *  makes the unaligned window scan cheap. */
    void scanTables() {
        for (MemoryBlock b : currentProgram.getMemory().getBlocks()) {
            if (!b.isInitialized()) continue;
            long lo = b.getStart().getOffset();
            int n = (int) (b.getEnd().getOffset() - lo + 1);
            if (n < 8) continue;
            byte[] bytes = new byte[n];
            try {
                currentProgram.getMemory().getBytes(b.getStart(), bytes);
            }
            catch (Exception e) {
                continue;
            }
            int[] dw = new int[n];
            for (int i = 0; i + 3 < n; i++)
                dw[i] = (bytes[i] & 0xff) | ((bytes[i + 1] & 0xff) << 8)
                      | ((bytes[i + 2] & 0xff) << 16) | ((bytes[i + 3] & 0xff) << 24);
            for (int i = 0; i + 3 < n; i++) {
                long v = dw[i] & 0xffffffffL;
                if (!inCode(v)) continue;
                int cnt = 0;
                int from = Math.max(0, i - 64), to = Math.min(n - 4, i + 64);
                for (int k = from; k <= to; k++)
                    if (inCode(dw[k] & 0xffffffffL)) cnt++;
                if (cnt >= MIN_IN_WINDOW)
                    candidates.putIfAbsent(v, String.format("table at 0x%08x", lo + i));
            }
        }
    }

    /** "MOV reg,0x6a0b7" / "PUSH 0x6a0b7": a code address loaded as a constant.  The
     *  constant can arrive as a Scalar, as an Address object (Ghidra makes a reference out
     *  of a value that points into the program) or only as a p-code constant, so all three
     *  are collected.  Only instructions *inside a function* count: an immediate in code
     *  the analysis could not place is as likely to be a number in a data table as a
     *  callback address, and those false positives are what the decompiler chokes on. */
    void scanImmediates() {
        for (Instruction i : currentProgram.getListing().getInstructions(true)) {
            if (currentProgram.getFunctionManager().getFunctionContaining(i.getAddress()) == null)
                continue;
            for (int k = 0; k < i.getNumOperands(); k++) {
                for (Object o : i.getOpObjects(k)) {
                    long v = -1;
                    if (o instanceof Scalar) v = ((Scalar) o).getUnsignedValue();
                    if (o instanceof ghidra.program.model.address.Address)
                        v = ((ghidra.program.model.address.Address) o).getOffset();
                    if (v >= 0 && inCode(v) && v != i.getAddress().getOffset())
                        candidates.putIfAbsent(v, String.format("operand of %s", i.getAddress()));
                }
            }
            for (PcodeOp op : i.getPcode()) {
                for (Varnode n : op.getInputs()) {
                    if (!n.isConstant() || n.getSize() < 4) continue;
                    long v = n.getOffset() & 0xffffffffL;
                    if (inCode(v) && v != i.getAddress().getOffset())
                        candidates.putIfAbsent(v, String.format("p-code constant in %s", i.getAddress()));
                }
            }
        }
    }

    /** Direct call/jump targets that are still outside every function. */
    TreeSet<Long> transferTargets() {
        TreeSet<Long> out = new TreeSet<>();
        for (Instruction i : currentProgram.getListing().getInstructions(true)) {
            for (PcodeOp op : i.getPcode()) {
                int oc = op.getOpcode();
                if (oc != PcodeOp.CALL && oc != PcodeOp.BRANCH && oc != PcodeOp.CBRANCH) continue;
                Varnode t = op.getInput(0);
                long v;
                if (t.isConstant() || t.isAddress()) v = t.getOffset();
                else continue;
                if (!inCode(v)) continue;
                if (currentProgram.getFunctionManager().getFunctionContaining(toAddr(v)) != null) continue;
                out.add(v);
            }
        }
        return out;
    }

    /** A function that was created where the program *writes* is not a function: the
     *  Watcom startup patches the DS operand word at 0x63c4d, and the function an earlier
     *  pass created there swallowed the real entry at 0x63c50.  Drop it so the address can
     *  be decoded again. */
    int dropFunctionsOnWrittenData(File report) throws Exception {
        List<Function> drop = new ArrayList<>();
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            long e = f.getEntryPoint().getOffset();
            if (written.contains(e)) drop.add(f);
        }
        for (Function f : drop) {
            long e = f.getEntryPoint().getOffset();
            removeFunction(f);
            clearListing(toAddr(e), toAddr(e + 15));
        }
        return drop.size();
    }

    /** Addresses the program writes to are data, never code: the Watcom startup patches
     *  the DS operand at 0x63c4d, and a function created there hides the real entry that
     *  follows it. */
    void collectWritten() {
        for (Instruction i : currentProgram.getListing().getInstructions(true)) {
            // a store to a segment-relative address has no constant operand (the p-code
            // computes segment(sel,off) into a temporary), but Ghidra records a WRITE
            // reference to the target - that is what catches the patched word at 0x63c4d
            for (ghidra.program.model.symbol.Reference r : i.getReferencesFrom()) {
                if (!r.getReferenceType().isWrite()) continue;
                if (r.getToAddress() == null) continue;
                long v = r.getToAddress().getOffset();
                if (inCode(v)) written.add(v);
            }
            for (PcodeOp op : i.getPcode()) {
                int oc = op.getOpcode();
                Varnode to = null;
                if (oc == PcodeOp.STORE) to = op.getInput(1);
                else if (oc == PcodeOp.COPY) to = op.getOutput();
                if (to == null) continue;
                long v;
                if (to.isConstant() || to.isAddress()) v = to.getOffset();
                else continue;
                if (inCode(v)) written.add(v);
            }
        }
    }

    /** A function starts after a terminator, after alignment padding, or with a prologue. */
    boolean looksLikeFunctionStart(long off) throws Exception {
        Address a = toAddr(off);
        Instruction here = getInstructionAt(a);
        if (here == null) {
            // the address can be *inside* an instruction the sweep decoded from a stray
            // offset (0x63c50 sits in the middle of the two "ADD" bytes that follow the
            // data word at 0x63c4d): drop that instruction and decode from the entry
            Instruction covering = getInstructionContaining(a);
            if (covering != null && !covering.getAddress().equals(a)) {
                clearListing(covering.getAddress(), covering.getMaxAddress());
            }
            if (!disassemble(a)) return false;
            here = getInstructionAt(a);
            if (here == null) return false;
        }
        Instruction prev = getInstructionBefore(a);
        if (prev != null) {
            String m = prev.getMnemonicString().toUpperCase();
            if (m.startsWith("RET") || m.startsWith("IRET") || m.equals("JMP") || m.equals("HLT")
                || m.equals("INT3") || m.equals("INT"))
                return true;
        }
        // alignment padding in front of the entry
        if (off >= 1) {
            try {
                int p = getByte(toAddr(off - 1)) & 0xff;
                if (p == 0xCC || p == 0x90 || p == 0x00) return true;
            }
            catch (Exception e) { /* nothing there */ }
        }
        // Watcom prologue: push ebx/ecx/edx/esi/edi/ebp, then mov ebp,esp
        try {
            int b0 = getByte(a) & 0xff;
            int b1 = getByte(a.add(1)) & 0xff;
            if (b0 == 0x89 && b1 == 0xE5) return true;
            int k = 0;
            while (k < 6) {
                int b = getByte(a.add(k)) & 0xff;
                if (b < 0x50 || b > 0x57) break;
                k++;
            }
            if (k > 0) {
                int b = getByte(a.add(k)) & 0xff;
                if (b == 0x89) {
                    int b2 = getByte(a.add(k + 1)) & 0xff;
                    if (b2 == 0xE5) return true;
                }
                // a bare push series is how the interrupt/leaf stubs start
                if (k >= 2) return true;
            }
        }
        catch (Exception e) { /* not enough bytes */ }
        return false;
    }

    Function apply(long off) throws Exception {
        Address a = toAddr(off);
        Function f = createFunction(a, null);
        if (f != null && plausible(f)) return f;
        if (f != null) removeFunction(f);
        // the sweep left bytes here undefined or decoded from a stray offset: re-decode
        clearListing(a, a.add(15));
        if (!disassemble(a)) return null;
        f = createFunction(a, null);
        if (f != null && plausible(f)) return f;
        if (f != null) removeFunction(f);
        return null;
    }

    /** Is this decoded body a function, or data that happened to disassemble?
     *
     *  Every Watcom function ends in a control transfer - RET, RET n, a tail JMP, or the
     *  int3/iret of an interrupt stub - so a body that simply runs off the end of its
     *  listing is far more likely to be a data blob the linear sweep turned into
     *  instructions.  That distinction matters beyond tidiness: the decompiler analyses
     *  every function, and data-as-code is what once drove it to 116 GB. */
    boolean plausible(Function f) throws Exception {
        long size = f.getBody().getNumAddresses();
        if (size < 3 || size > 0x4000) return false;
        Instruction last = null;
        for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true))
            last = i;
        if (last == null) return false;
        String m = last.getMnemonicString().toUpperCase();
        return m.startsWith("RET") || m.startsWith("IRET") || m.equals("JMP") || m.equals("JMPF")
            || m.equals("HLT") || m.equals("INT3");
    }
}
