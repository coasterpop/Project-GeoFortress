"""Export patches/sfexa-test-quiet.patch (PS2X_WINDOW_QUIET) from the PS2Recomp tree.
The base is the file with the quiet lines taken out, so the patch applies after the rest of the chain.
usage: python export_quiet_patch.py [PS2Recomp root]"""
import difflib, os, sys

ROOT = sys.argv[1] if len(sys.argv) > 1 else r"C:\sfexa\PS2Recomp"
REL = "ps2xRuntime/src/lib/ps2_host_window.cpp"
OUT = os.path.join(os.path.dirname(__file__), "..", "..", "patches", "sfexa-test-quiet.patch")

new = open(os.path.join(ROOT, REL), "rb").read().decode()
nl = "\r\n" if "\r\n" in new else "\n"
old = new.replace("#include <cstdlib>" + nl, "", 1)
start = old.index("        // PS2X_WINDOW_QUIET=1")
end = old.index("        s_window = SDL_CreateWindow(", start)
old = old[:start] + old[end:]
old = old.replace("SDL_WINDOW_RESIZABLE | quietFlags);", "SDL_WINDOW_RESIZABLE);", 1)
# QUIET=2: the off-desktop placement after the window is created
start = old.index("        if (quietMode == '2')" + nl)
end = old.index("        }" + nl, start) + len("        }" + nl)
old = old[:start] + old[end:]
assert old != new
diff = difflib.unified_diff(old.splitlines(True), new.splitlines(True), "a/" + REL, "b/" + REL)
text = "diff --git a/%s b/%s\n" % (REL, REL) + "".join(diff)
open(OUT, "w", newline="").write(text)
print("wrote", os.path.normpath(OUT))
