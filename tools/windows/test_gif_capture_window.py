"""GPT6: exercise the actual capture function against empty and nonempty fields."""
from pathlib import Path
import subprocess

root=Path(__file__).resolve().parents[2]
text=(root.parent/'PS2Recomp/ps2xRuntime/src/lib/gs/gs_frontend.cpp').read_text()
start=text.index('    FILE *s_gifCapture = nullptr;')
end=text.index('    void gifCaptureWrite(',start)
work=root/'generated/gif_capture_window_test'
work.mkdir(parents=True,exist_ok=True)
for name in ('gif.req','gif.bin','gif_tmp.bin'):
    (work/name).unlink(missing_ok=True)
source=r'''
#include <cstdio>
#include <cstdlib>
#include <cstdint>
#include <string>
#include <cassert>
'''+text[start:end]+r'''
void request(){FILE *f=std::fopen("gif.req","wb");assert(f);std::fclose(f);}
int main(int argc,char **argv){
 assert(argc==2);_putenv_s("PS2X_CONTROL",argv[1]);
 request();for(int i=0;i<6;++i)gifCaptureOnLatch();assert(s_gifCapture);
 gifCaptureOnLatch();assert(s_gifCapture); // empty30-fps half-frame
 std::fputc(42,s_gifCapture);gifCaptureOnLatch();assert(!s_gifCapture);
 FILE *f=std::fopen("gif.bin","rb");assert(f && std::fgetc(f)==42);std::fclose(f);
 request();for(int i=0;i<6;++i)gifCaptureOnLatch();assert(s_gifCapture);
 for(int i=0;i<3;++i){gifCaptureOnLatch();assert(s_gifCapture);}
 gifCaptureOnLatch();assert(!s_gifCapture); // idle source is bounded
 assert(!std::fopen("gif.req","rb"));
 std::puts("GPT6: actual capture survives empty half-frame, saves commands, stops after4idle latches");
}
'''
(work/'test.cpp').write_text(source)
subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc',str(work/'test.cpp'),
    '/Fe:'+str(work/'test.exe')],cwd=work,check=True)
subprocess.run([str(work/'test.exe'),str(work)],cwd=work,check=True)
