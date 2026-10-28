"""GPT6: install opt-in SPU2 evidence hooks using exact source anchors."""
from pathlib import Path
import shutil

root = Path(__file__).resolve().parents[2]
target = root.parent / 'PS2Recomp/ps2xIOP/src/emulator/core'
source = target / 'iop_spu2.cpp'
text = source.read_text(encoding='utf-8')
if '#include "sfexa_spu_voice_trace.h"' not in text:
    anchor = '#include "iop_spu2.h"'
    if text.count(anchor) != 1:
        raise SystemExit('Unexpected SPU2 include anchor')
    text = text.replace(anchor, anchor + '\n#include "sfexa_spu_voice_trace.h"', 1)
    for function, event in [('keyOn', 'kon'), ('keyOff', 'koff')]:
        begin = text.index('void IopSpu2::' + function + '(')
        end = text.index('\n    void ', begin + 1)
        section = text[begin:end]
        anchor = '            Voice &voice = core.voices[v];'
        if section.count(anchor) != 1:
            raise SystemExit('Unexpected voice anchor: ' + function)
        section = section.replace(anchor, anchor + '\n            sfexaTraceSpuVoice("' + event + '", &core == &m_cores[1] ? 1 : 0, v, voice, m_ram.data(), RamHalfwords);', 1)
        text = text[:begin] + section + text[end:]
    backup = root / 'generated/audio_trace_source_before_gpt6.cpp'
    if not backup.exists():
        shutil.copy2(source, backup)
    source.write_text(text, encoding='utf-8', newline='\n')
shutil.copy2(Path(__file__).with_name('sfexa_spu_voice_trace.h'), target / 'sfexa_spu_voice_trace.h')
rpc = target.parent / 'services/iop_rpc.cpp'
text = rpc.read_text(encoding='utf-8')
if 'sfexaTraceSoundRpc(m_host, request);' not in text:
    anchor = '#include "iop_rpc.h"'
    if text.count(anchor) != 1:
        raise SystemExit('Unexpected RPC include anchor')
    text = text.replace(anchor, anchor + '\n#include "../core/sfexa_spu_voice_trace.h"', 1)
    anchor = '        const RpcServer server = serverIt->second;'
    if text.count(anchor) != 1:
        raise SystemExit('Unexpected RPC server anchor')
    text = text.replace(anchor, anchor + '\n        sfexaTraceSoundRpc(m_host, request);', 1)
    backup = root / 'generated/audio_trace_rpc_before_gpt6.cpp'
    if not backup.exists():
        shutil.copy2(rpc, backup)
    rpc.write_text(text, encoding='utf-8', newline='\n')
if 'sfexaTraceSoundRpcReply(m_host, request);' not in text:
    anchor = '        result.handled = true;'
    if text.count(anchor) != 1:
        raise SystemExit('Unexpected RPC reply anchor')
    text = text.replace(anchor, '        sfexaTraceSoundRpcReply(m_host, request);\n' + anchor, 1)
    rpc.write_text(text, encoding='utf-8', newline='\n')
print('GPT6: opt-in SPU2 voice and RPC request/reply evidence hooks installed')
