// Tubular Worlds: export the decompiled C of every function plus an index of the program.
//
// Output (arg 0 = output directory):
//   ALL.c              every function, address order, one block per function
//   functions/*.c      one file per function
//   INDEX.txt          address, name, size, parameters, callers, callees
//
// Ghidra derives symbol names from string contents ("s_>>1234..."), which are not
// valid C identifiers; the export sanitizes those names so ALL.c is real C.
//
//@category Tubular
import ghidra.app.decompiler.DecompInterface;
import ghidra.app.decompiler.DecompileOptions;
import ghidra.app.decompiler.DecompileResults;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.address.Address;
import ghidra.program.model.listing.Function;
import ghidra.program.model.listing.FunctionManager;
import ghidra.program.model.listing.Parameter;
import ghidra.program.model.symbol.Reference;
import java.io.BufferedWriter;
import java.io.File;
import java.io.FileWriter;
import java.io.PrintWriter;
import java.util.ArrayList;
import java.util.List;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public class DecompileAll extends GhidraScript {

    /** Decompiler-generated names for string data: s_<contents>_<seg>_<offset>. */
    private static final Pattern STRING_NAME =
        Pattern.compile("\\bs_[A-Za-z0-9_>./\\\\+]*_[0-9a-fA-F]{4}_[0-9a-fA-F]{4,6}\\b");

    /**
     * Piece access: Ghidra prints "value._<byteoffset>_<bytesize>_" when only part of a
     * value is used (DAT_1000_00d1._1_1_ = byte 1 of a word).  Rewrite it into a real
     * sub-object access so it stays both readable and an lvalue.
     */
    private static final Pattern PIECE =
        Pattern.compile("\\b([A-Za-z_][A-Za-z0-9_]*)\\._(\\d+)_(\\d+)_");

    static String fixIdentifiers(String c) {
        Matcher m = STRING_NAME.matcher(c);
        StringBuffer sb = new StringBuffer();
        while (m.find())
            m.appendReplacement(sb, Matcher.quoteReplacement(m.group().replaceAll("[^A-Za-z0-9_]", "_")));
        m.appendTail(sb);
        c = sb.toString();

        m = PIECE.matcher(c);
        sb = new StringBuffer();
        while (m.find()) {
            int off = Integer.parseInt(m.group(2));
            int sz = Integer.parseInt(m.group(3));
            String type = sz == 1 ? "uint8_t" : sz == 2 ? "uint16_t" : sz == 4 ? "uint32_t" : "uint8_t";
            m.appendReplacement(sb, Matcher.quoteReplacement(
                String.format("(*(%s *)((uint8_t *)&%s + %d))", type, m.group(1), off)));
        }
        m.appendTail(sb);
        return sb.toString();
    }

    /** Returns a reason when the decompiler output cannot be compiled as C, else null. */
    static String notCode(String c) {
        if (c.contains("unique")) return "p-code temporaries leaked (bytes are data, not code)";
        if (c.contains("\n    ...") || c.contains("\n  ...")) return "the decompiler could not represent this code";
        if (c.contains("halt_baddata")) return "unimplemented instruction";
        if (c.matches("(?s).*\\bunkbyte\\d+\\b.*")) return "unknown byte-sized operand";
        if (c.matches("(?s).*\\buRam[0-9a-f]{8}\\b.*")) return "untyped RAM access";
        return null;
    }

    static String stub(String name, String why) {
        return "void " + name + "(void)\n{\n    /* not decompiled: " + why.replace("*/", "* /") + " */\n}";
    }

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File outDir = new File(a.length > 0 ? a[0] : "re/decomp_all/app");
        File perDir = new File(outDir, "functions");
        perDir.mkdirs();
        // Old outputs must not survive a re-run: the function set changes when the
        // analysis changes, and stale files make the folder lie about the program.
        File[] stale = perDir.listFiles();
        if (stale != null) for (File s : stale) if (s.getName().endsWith(".c")) s.delete();

        DecompileOptions opts = new DecompileOptions();
        opts.grabFromProgram(currentProgram);
        DecompInterface di = new DecompInterface();
        di.setOptions(opts);
        di.toggleCCode(true);
        di.toggleSyntaxTree(false);
        di.setSimplificationStyle("decompile");
        if (!di.openProgram(currentProgram))
            throw new Exception("decompiler could not open the program");

        FunctionManager fm = currentProgram.getFunctionManager();
        List<Function> functions = new ArrayList<>();
        for (Function f : fm.getFunctions(true)) functions.add(f);
        println("exporting " + functions.size() + " functions");

        int ok = 0, failed = 0, junk = 0;
        File allFile = new File(outDir, "ALL.c");
        try (PrintWriter all = new PrintWriter(new BufferedWriter(new FileWriter(allFile), 1 << 20));
             PrintWriter index = new PrintWriter(new BufferedWriter(new FileWriter(new File(outDir, "INDEX.txt")), 1 << 16))) {

            all.println("// " + currentProgram.getName() + " - decompiled with Ghidra "
                + getGhidraVersion() + " (" + currentProgram.getLanguageID() + ", "
                + currentProgram.getCompilerSpec().getCompilerSpecID() + ")");
            all.println("// image base " + currentProgram.getImageBase() + ", " + functions.size() + " functions");
            all.println("// 16-bit x86 real mode, small model: code at 0000:0000 (64 KiB), data segment (DGROUP)");
            all.println("// at the paragraph given by the DS context, stack after the image.");
            all.println("// Arguments are passed in registers (see the in_* variables), return value in AX.");
            all.println();

            index.println("# addr      size   params  name                                  callers -> callees");

            for (Function f : functions) {
                String name = f.getName();
                Address ep = f.getEntryPoint();
                long size = f.getBody().getNumAddresses();
                StringBuilder params = new StringBuilder();
                for (Parameter p : f.getParameters()) {
                    if (params.length() > 0) params.append(", ");
                    params.append(p.getDataType().getName()).append(' ').append(p.getName());
                }
                StringBuilder callers = new StringBuilder();
                for (Reference r : getReferencesTo(ep)) {
                    Function caller = fm.getFunctionContaining(r.getFromAddress());
                    if (caller != null && callers.indexOf(caller.getName()) < 0)
                        callers.append(callers.length() > 0 ? "," : "").append(caller.getName());
                }
                StringBuilder callees = new StringBuilder();
                for (Function c : f.getCalledFunctions(monitor)) {
                    if (callees.indexOf(c.getName()) < 0)
                        callees.append(callees.length() > 0 ? "," : "").append(c.getName());
                }

                index.printf("%08x  %6d  %-6s  %-36s  [%s] -> [%s]%n",
                    ep.getOffset(), size, String.valueOf(f.getParameterCount()), name, callers, callees);

                String body;
                DecompileResults res = di.decompileFunction(f, 300, monitor);
                if (res != null && res.decompileCompleted() && res.getDecompiledFunction() != null) {
                    body = fixIdentifiers(res.getDecompiledFunction().getC());
                    String why = notCode(body);
                    if (why != null) {
                        // bytes that the analyzers turned into instructions but that are really
                        // data (tables, fonts): the decompiler output cannot be compiled
                        body = stub(name, why);
                        junk++;
                    }
                    else ok++;
                }
                else {
                    body = stub(name, res == null ? "no result" : res.getErrorMessage());
                    failed++;
                }

                String header = "// ---- " + String.format("%06x", ep.getOffset()) + "  " + name
                    + "  (" + size + " bytes)  callers: [" + callers + "]";
                all.println(header);
                all.println(body);
                all.println();

                String safe = name.replaceAll("[^A-Za-z0-9_.-]", "_");
                File per = new File(perDir, String.format("%06x_%s.c", ep.getOffset(), safe));
                try (PrintWriter pw = new PrintWriter(new BufferedWriter(new FileWriter(per)))) {
                    pw.println("// " + header);
                    pw.println(body);
                }
            }
        }
        finally {
            di.dispose();
        }
        println("DecompileAll: " + ok + " ok, " + junk + " data, " + failed + " failed -> " + allFile.getAbsolutePath());
    }
}
