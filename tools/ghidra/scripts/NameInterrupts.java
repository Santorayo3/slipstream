// Tubular: give the interrupt wrappers real names.
//
// The game wraps every DOS/BIOS service in a tiny near function (int 21h with AH=0x40
// is FUN_0000_083d, AH=0x48 is FUN_0000_07f6, int 10h is FUN_0000_0f82, ...).  Naming
// those functions makes the call sites readable: "dos21_write()" instead of
// "FUN_0000_083d()".
//
// A function qualifies when its whole body is a service setup plus one INT (no other
// INT and at most MAX_INSNS instructions).
//
// Output: arg 0 = report file.
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.FunctionManager;
import ghidra.program.model.listing.Instruction;
import ghidra.program.model.scalar.Scalar;
import ghidra.program.model.symbol.SourceType;
import java.io.File;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;

public class NameInterrupts extends GhidraScript {

    static final int MAX_INSNS = 14;

    static final Map<Integer, String> DOS21 = new HashMap<>();
    static final Map<Integer, String> BIOS10 = new HashMap<>();

    static {
        DOS21.put(0x00, "terminate");
        DOS21.put(0x01, "getchar");
        DOS21.put(0x02, "putchar");
        DOS21.put(0x06, "console_io");
        DOS21.put(0x07, "getchar_nofilter");
        DOS21.put(0x08, "getchar_noecho");
        DOS21.put(0x09, "print_string");
        DOS21.put(0x0A, "buffered_input");
        DOS21.put(0x0B, "input_status");
        DOS21.put(0x0C, "flush_input");
        DOS21.put(0x19, "get_drive");
        DOS21.put(0x1A, "set_dta");
        DOS21.put(0x25, "set_vector");
        DOS21.put(0x2A, "get_date");
        DOS21.put(0x2C, "get_time");
        DOS21.put(0x30, "get_version");
        DOS21.put(0x33, "ctrl_break");
        DOS21.put(0x35, "get_vector");
        DOS21.put(0x36, "free_space");
        DOS21.put(0x3B, "chdir");
        DOS21.put(0x3D, "open");
        DOS21.put(0x3E, "close");
        DOS21.put(0x3F, "read");
        DOS21.put(0x40, "write");
        DOS21.put(0x41, "delete");
        DOS21.put(0x42, "seek");
        DOS21.put(0x43, "attributes");
        DOS21.put(0x44, "ioctl");
        DOS21.put(0x45, "dup");
        DOS21.put(0x47, "get_cwd");
        DOS21.put(0x48, "alloc");
        DOS21.put(0x49, "free");
        DOS21.put(0x4A, "setblock");
        DOS21.put(0x4C, "exit");
        DOS21.put(0x4D, "get_return_code");
        DOS21.put(0x4E, "find_first");
        DOS21.put(0x4F, "find_next");
        DOS21.put(0x56, "rename");
        BIOS10.put(0x00, "set_mode");
        BIOS10.put(0x01, "set_cursor_shape");
        BIOS10.put(0x02, "set_cursor");
        BIOS10.put(0x03, "get_cursor");
        BIOS10.put(0x05, "set_page");
        BIOS10.put(0x06, "scroll_up");
        BIOS10.put(0x07, "scroll_down");
        BIOS10.put(0x08, "read_char_attr");
        BIOS10.put(0x09, "write_char_attr");
        BIOS10.put(0x0A, "write_char");
        BIOS10.put(0x0C, "write_pixel");
        BIOS10.put(0x0D, "read_pixel");
        BIOS10.put(0x0F, "get_mode");
        BIOS10.put(0x10, "set_palette");
        BIOS10.put(0x12, "set_block");
        BIOS10.put(0x13, "write_string");
        BIOS10.put(0x1A, "get_display_combination");
        BIOS10.put(0x1B, "get_functionality");
    }

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File report = new File(a.length > 0 ? a[0] : "re/interrupts.txt");
        FunctionManager fm = currentProgram.getFunctionManager();
        List<Function> all = new ArrayList<>();
        for (Function f : fm.getFunctions(true)) all.add(f);
        Set<String> used = new HashSet<>();
        for (Function f : all) used.add(f.getName());

        int named = 0;
        report.getParentFile().mkdirs();
        try (PrintWriter w = new PrintWriter(report, "UTF-8")) {
            for (Function f : all) {
                String name = serviceName(f);
                if (name == null) continue;
                if (f.getName().equals(name)) continue;   // named by an earlier export run
                String unique = name;
                int n = 1;
                while (used.contains(unique)) unique = name + "_" + Integer.toHexString(n++);
                try {
                    w.println(String.format("%s  %-24s -> %s", f.getEntryPoint(), f.getName(), unique));
                    used.remove(f.getName());
                    f.setName(unique, SourceType.USER_DEFINED);
                    used.add(unique);
                    named++;
                }
                catch (Exception e) {
                    w.println(f.getEntryPoint() + " FAILED " + e);
                }
            }
        }
        println("NameInterrupts: " + named + " wrappers named -> " + report.getAbsolutePath());
    }

    String serviceName(Function f) {
        List<Instruction> insns = new ArrayList<>();
        for (Instruction i : currentProgram.getListing().getInstructions(f.getBody(), true))
            insns.add(i);
        if (insns.isEmpty() || insns.size() > MAX_INSNS) return null;

        Instruction intInsn = null;
        int vector = -1;
        for (Instruction i : insns) {
            if (!i.getMnemonicString().equalsIgnoreCase("INT")) continue;
            if (intInsn != null) return null;      // more than one interrupt: not a wrapper
            intInsn = i;
            Object[] ops = i.getOpObjects(0);
            if (ops.length == 1 && ops[0] instanceof Scalar) vector = (int)((Scalar) ops[0]).getUnsignedValue();
        }
        if (intInsn == null || vector < 0) return null;

        int ah = immediateReg(insns, "AH", intInsn.getAddress());
        String svc = null;
        if (vector == 0x21 && ah >= 0) svc = DOS21.get(ah);
        if (vector == 0x10 && ah >= 0) svc = BIOS10.get(ah);

        String prefix = vector == 0x21 ? "dos21" : vector == 0x10 ? "bios10" : String.format("int%02x", vector);
        if (svc != null) return prefix + "_" + svc;
        return prefix;
    }

    /** Last immediate loaded into the 8-bit register before the interrupt, or -1. */
    int immediateReg(List<Instruction> insns, String reg, Address before) {
        int value = -1;
        for (Instruction i : insns) {
            if (i.getAddress().compareTo(before) >= 0) break;
            if (!i.getMnemonicString().equalsIgnoreCase("MOV")) continue;
            Object[] dst = i.getOpObjects(0);
            if (dst.length != 1) continue;
            String d = dst[0] instanceof ghidra.program.model.lang.Register
                ? ((ghidra.program.model.lang.Register) dst[0]).getName() : dst[0].toString();
            if (!d.equalsIgnoreCase(reg)) continue;
            Object[] src = i.getOpObjects(1);
            if (src.length == 1 && src[0] instanceof Scalar)
                value = (int)((Scalar) src[0]).getUnsignedValue();
        }
        return value;
    }
}
