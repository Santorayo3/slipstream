// Tubular: make every symbol name a valid C identifier.
//
// Ghidra builds symbol names from string data, so the ASCII strings in this game
// produce names such as s_>>1234567890>>>>QWERTZ... which the decompiler then prints
// verbatim - and no C compiler accepts them.  Every symbol whose name is not a plain
// identifier is renamed to its sanitized form (plus the address if that collides).
//
// Output: arg 0 = report file.
//@category Tubular
import ghidra.app.script.GhidraScript;
import ghidra.program.model.symbol.SourceType;
import ghidra.program.model.symbol.Symbol;
import ghidra.program.model.symbol.SymbolIterator;
import ghidra.program.model.symbol.SymbolTable;
import java.io.File;
import java.io.PrintWriter;
import java.util.HashSet;
import java.util.Set;

public class SanitizeSymbols extends GhidraScript {

    static boolean valid(String s) {
        if (s == null || s.isEmpty()) return false;
        if (!Character.isLetter(s.charAt(0)) && s.charAt(0) != '_') return false;
        for (int i = 1; i < s.length(); i++) {
            char c = s.charAt(i);
            if (!Character.isLetterOrDigit(c) && c != '_') return false;
        }
        return true;
    }

    static String sanitize(String s) {
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < s.length() && b.length() < 60; i++) {
            char c = s.charAt(i);
            b.append(Character.isLetterOrDigit(c) || c == '_' ? c : '_');
        }
        if (b.length() == 0) b.append('_');
        if (Character.isDigit(b.charAt(0))) b.insert(0, '_');
        return b.toString();
    }

    @Override
    public void run() throws Exception {
        String[] a = getScriptArgs();
        File report = new File(a.length > 0 ? a[0] : "re/symbols-sanitized.txt");
        SymbolTable st = currentProgram.getSymbolTable();
        Set<String> used = new HashSet<>();
        SymbolIterator it = st.getAllSymbols(true);
        while (it.hasNext()) used.add(it.next().getName());

        int renamed = 0, failed = 0;
        report.getParentFile().mkdirs();
        try (PrintWriter w = new PrintWriter(report, "UTF-8")) {
            it = st.getAllSymbols(true);
            while (it.hasNext()) {
                Symbol s = it.next();
                if (s.isExternal()) continue;
                String name = s.getName();
                if (valid(name)) continue;
                String base = sanitize(name);
                String candidate = base;
                int n = 1;
                while (used.contains(candidate))
                    candidate = base + "_" + Integer.toHexString(n++);
                try {
                    s.setName(candidate, SourceType.USER_DEFINED);
                    used.remove(name);
                    used.add(candidate);
                    renamed++;
                    w.println(s.getAddress() + "  " + name + "  ->  " + candidate);
                }
                catch (Exception e) {
                    failed++;
                    w.println(s.getAddress() + "  " + name + "  FAILED " + e.getMessage());
                }
            }
        }
        println("SanitizeSymbols: " + renamed + " renamed, " + failed + " failed");
    }
}
