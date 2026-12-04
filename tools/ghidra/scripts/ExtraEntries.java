// Tubular: turn known code entry points into functions.
//
// The program calls some code through pointer tables that only exist at run time (the
// action-script handlers of the level engine, for example).  Recursive descent cannot
// find those, so a table word can point one or two bytes away from where the analyzer
// decided a function starts - and then the whole body is decoded from the wrong offset.
//
// The list file (tools\ghidra\entries\<target>.txt) holds one directive per line:
//
//   0x90cc              one entry point
//   range 0xa78f 0xca36 every "code pointer table" word that points into this address
//                       range is an entry point.  A word counts as part of a table when
//                       at least MIN_IN_WINDOW words of the surrounding 32 bytes also
//                       point into a code range, which keeps stray data words out.
//   force 0xb724 0xb753 one function spans this range (end exclusive): drop whatever the
//                       misaligned pre-disassembly decoded here, decode again from the
//                       start and make that a function.  Needed where a stray padding
//                       byte (the compiler aligns functions to even addresses) threw the
//                       linear sweep off, so the analyzer cut the body short and left
//                       instructions in the middle of it that belong to no function.
//
// Addresses that already sit inside a function are left alone, so overlapping false
// positives are harmless as long as the region is processed in ascending order.
//
// The addresses come from the runtime report ("entry XXXX is not an instruction of
// fn_YYYYYY", "bad call to XXXX") and from the pointer tables in the image.
//
//   arg0 = list file
//   arg1 = report file
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.mem.MemoryBlock;
import java.io.File;
import java.io.PrintWriter;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;
import java.util.TreeSet;

public class ExtraEntries extends GhidraScript {

    static final int WINDOW = 32;        // bytes around a candidate word
    static final int MIN_IN_WINDOW = 4;  // code-pointer words needed to call it a table

    List<long[]> codeRanges = new ArrayList<>();   // address ranges of the CODE block(s)
    List<long[]> dataRanges = new ArrayList<>();   // address ranges to scan for pointers

    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        File list = new File(args[0]);
        File report = new File(args.length > 1 ? args[1] : args[0] + ".report.txt");
        report.getParentFile().mkdirs();
        if (!list.isFile()) {
            println("ExtraEntries: no entry list at " + list.getAbsolutePath());
            return;
        }

        TreeSet<Long> listed = new TreeSet<>();
        List<long[]> wanted = new ArrayList<>();
        List<long[]> forced = new ArrayList<>();
        for (String raw : Files.readAllLines(list.toPath())) {
            String line = strip(raw);
            if (line.isEmpty()) continue;
            String[] f = line.split("\\s+");
            if (f[0].equalsIgnoreCase("range") && f.length >= 3) {
                wanted.add(new long[] { Long.decode(f[1]), Long.decode(f[2]) });
                continue;
            }
            if (f[0].equalsIgnoreCase("force") && f.length >= 3) {
                forced.add(new long[] { Long.decode(f[1]), Long.decode(f[2]) });
                continue;
            }
            listed.add(Long.decode(f[0]));
        }
        classifyBlocks();

        TreeSet<Long> scanned = new TreeSet<>();
        for (long[] r : wanted) collectTablePointers(r[0], r[1], scanned);

        int applied = 0, skipped = 0, forcedCount = 0;
        try (PrintWriter w = new PrintWriter(report, "UTF-8")) {
            for (long[] win : forced)
                if (forceWindow(win[0], win[1], w)) forcedCount++;
            TreeSet<Long> all = new TreeSet<>(listed);
            all.addAll(scanned);
            for (long offset : all) {
                if (apply(offset, listed.contains(offset), w)) applied++;
                else skipped++;
            }
            w.println(String.format("%d entry points applied, %d skipped, %d ranges forced",
                applied, skipped, forcedCount));
        }
        println("ExtraEntries: " + applied + " entry points (" + listed.size() + " listed, "
            + scanned.size() + " from tables), " + forcedCount + "/" + forced.size()
            + " ranges forced -> " + report.getAbsolutePath());
    }

    /**
     * Re-decode [start, end) from scratch and make `start` a function.
     *
     * Used where a stray padding byte in front of a function made the linear sweep decode
     * the wrong instruction boundaries, so the analyzer could not lay the body out over
     * the (correct) bytes that follow.  Everything the misalignment left behind inside the
     * range is dropped: artifact functions, the instructions decoded from the wrong offset
     * and the undefined gaps between them.  Idempotent - a range that already decodes
     * correctly comes out the same.
     */
    boolean forceWindow(long start, long endExclusive, PrintWriter w) throws Exception {
        long last = endExclusive - 1;
        if (endExclusive <= start) {
            w.println(String.format("%04x  force: empty range", start));
            return false;
        }
        int dropped = 0;
        /* Drop not only the functions that start in the range but also one that only
         * overlaps it: a misaligned sweep can make the pad byte in front of the real
         * entry a function of its own, and clearing just [start, end) would leave that
         * artifact (and its bytes before start) behind.  With the whole function gone
         * the pad is undefined data and cannot be called. */
        List<Function> drop = new ArrayList<>();
        for (Function f : currentProgram.getFunctionManager().getFunctions(true)) {
            long e = f.getEntryPoint().getOffset();
            Address bodyMax = f.getBody().getMaxAddress();
            long m = bodyMax == null ? e : bodyMax.getOffset();
            if ((e >= start && e < endExclusive) || (e <= last && m >= start))
                drop.add(f);
        }
        for (Function f : drop) {
            Address from = f.getEntryPoint();
            Address to = f.getBody().getMaxAddress();
            if (to != null && to.getOffset() > last) to = toAddr(last);
            if (from.getOffset() < start && to != null) clearListing(from, to);
            removeFunction(f);
            dropped++;
        }
        clearListing(toAddr(start), toAddr(last));
        disassemble(toAddr(start));

        // the flow from the entry covers the body; sweep what it cannot reach (code after
        // an unconditional jump, a byte the decoder rejected) the way MzPrep does
        int swept = 0;
        Address addr = toAddr(start);
        while (addr.getOffset() <= last && !monitor.isCancelled()) {
            Instruction here = getInstructionAt(addr);
            if (here == null) {
                if (disassemble(addr)) {
                    swept++;
                    here = getInstructionAt(addr);
                    if (here == null) break;
                    addr = here.getMaxAddress().add(1);
                    continue;
                }
                addr = addr.add(1);
            }
            else {
                addr = here.getMaxAddress().add(1);
            }
        }

        Function f = createFunction(toAddr(start), null);
        long size = f == null ? 0 : f.getBody().getNumAddresses();
        if (f == null || size < 3) {
            if (f != null) removeFunction(f);
            w.println(String.format("%04x..%04x  force: no code (%d bytes, %d dropped, %d swept)",
                start, last, size, dropped, swept));
            return false;
        }
        w.println(String.format("%04x..%04x  forced -> %s (%d bytes), %d functions dropped, %d instructions swept",
            start, last, f.getName(), size, dropped, swept));
        return true;
    }

    void classifyBlocks() {
        for (MemoryBlock b : currentProgram.getMemory().getBlocks()) {
            if (!b.isInitialized()) continue;
            long[] r = { b.getStart().getOffset(), b.getEnd().getOffset() };
            String n = b.getName().toUpperCase();
            if (n.contains("CODE")) codeRanges.add(r);
            else if (!n.contains("STACK")) dataRanges.add(r);
        }
    }

    boolean inCode(long v) {
        for (long[] r : codeRanges) if (v >= r[0] && v <= r[1]) return true;
        return false;
    }

    /** Words of the data area that point into [start, end] and sit in a pointer table. */
    void collectTablePointers(long start, long end, TreeSet<Long> out) throws Exception {
        for (long[] d : dataRanges) {
            int n = (int)(d[1] - d[0] + 1);
            int[] w = new int[n];
            for (int i = 0; i + 1 < n; i++) {
                Address a = toAddr(d[0] + i);
                w[i] = (getByte(a) & 0xff) | ((getByte(toAddr(d[0] + i + 1)) & 0xff) << 8);
            }
            for (int i = 0; i + 1 < n; i++) {
                if (w[i] < start || w[i] > end) continue;
                int lo = Math.max(0, i - WINDOW), hi = Math.min(n - 2, i + WINDOW);
                int ctx = 0;
                for (int k = lo; k <= hi; k++) if (inCode(w[k])) ctx++;
                if (ctx >= MIN_IN_WINDOW) out.add((long) w[i]);
            }
        }
    }

    /** @return true if a function was created */
    boolean apply(long offset, boolean isListed, PrintWriter w) throws Exception {
        Address a = toAddr(offset);
        Function existing = getFunctionAt(a);
        if (existing != null) {
            // keep real functions; drop one-instruction stubs left by an earlier run
            if (existing.getBody().getNumAddresses() >= 3) return false;
            removeFunction(existing);
        }
        Function owner = getFunctionContaining(a);
        if (owner != null) {
            if (!isListed) return false;      // a table value inside a known function: ignore
            // the analyzer decoded across this address; re-decode from it so the new
            // function starts on a real instruction boundary
            Address end = owner.getBody().getMaxAddress();
            clearListing(a, end);
            disassemble(a);
            w.println(String.format("%04x  split out of %s (%s..%s)", offset, owner.getName(),
                owner.getEntryPoint(), end));
        }
        else {
            Instruction covering = getInstructionContaining(a);
            if (covering != null && !covering.getAddress().equals(a)) {
                // a stray byte (the compiler pads functions to even addresses) was folded
                // into an instruction; drop it and decode from the real entry
                clearListing(covering.getAddress(), covering.getMaxAddress());
                disassemble(a);
            }
            else if (covering == null) {
                disassemble(a);
            }
        }
        Function f = createFunction(a, null);
        long size = f == null ? 0 : f.getBody().getNumAddresses();
        if (size < 3) {
            // the analysis left bytes here undefined (it could not place them in any
            // function); drop the surroundings and decode from the entry again
            if (f != null) removeFunction(f);
            clearListing(a, a.add(15));
            disassemble(a);
            f = createFunction(a, null);
            size = f == null ? 0 : f.getBody().getNumAddresses();
        }
        if (f == null || size < 3) {
            if (f != null) removeFunction(f);
            w.println(String.format("%04x  not code (%d bytes)", offset, size));
            return false;
        }
        w.println(String.format("%04x  -> %s (%d bytes)", offset, f.getName(), size));
        return true;
    }

    static String strip(String raw) {
        String line = raw.trim();
        int cut = line.indexOf(';');
        if (cut < 0) cut = line.indexOf('#');
        if (cut >= 0) line = line.substring(0, cut).trim();
        return line;
    }
}
