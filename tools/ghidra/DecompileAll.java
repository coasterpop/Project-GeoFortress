// Decompile every function (or the listed addresses) of the current program to <outdir>/<addr>.c
// args: <outdir> [hexaddr ...]
import ghidra.app.decompiler.*;
import ghidra.app.script.GhidraScript;
import ghidra.program.model.listing.*;
import ghidra.program.model.address.*;
import java.io.*;
import java.util.*;

public class DecompileAll extends GhidraScript {
    @Override
    public void run() throws Exception {
        String[] args = getScriptArgs();
        File out = new File(args[0]);
        out.mkdirs();
        DecompInterface di = new DecompInterface();
        di.openProgram(currentProgram);
        List<Function> funcs = new ArrayList<>();
        if (args.length > 1) {
            for (int i = 1; i < args.length; i++) {
                Address a = toAddr(Long.parseLong(args[i], 16));
                Function f = getFunctionContaining(a);
                if (f != null) funcs.add(f);
                else println("no function at " + args[i]);
            }
        } else {
            for (Function f : currentProgram.getFunctionManager().getFunctions(true)) funcs.add(f);
        }
        int n = 0, fail = 0;
        for (Function f : funcs) {
            if (monitor.isCancelled()) break;
            String name = String.format("%08x", f.getEntryPoint().getOffset());
            File file = new File(out, name + ".c");
            if (args.length == 1 && file.exists()) continue;
            DecompileResults r = di.decompileFunction(f, 60, monitor);
            String text;
            if (r != null && r.decompileCompleted()) text = r.getDecompiledFunction().getC();
            else { text = "// decompile failed: " + (r == null ? "null" : r.getErrorMessage()) + "\n"; fail++; }
            try (Writer w = new OutputStreamWriter(new FileOutputStream(file), "UTF-8")) {
                w.write("// " + f.getName() + " @ " + name + "\n" + text);
            }
            if (++n % 500 == 0) println("decompiled " + n);
        }
        println("done " + n + " failed " + fail);
        di.dispose();
    }
}
