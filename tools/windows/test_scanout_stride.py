"""GPT6: compile the actual GS frame-copy method against packed/padded fixtures."""
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[2]
path = root.parent / 'PS2Recomp/ps2xRuntime/src/lib/gs/gs_frontend.cpp'
text = path.read_text()
method = text[text.index('bool GS::copyLatchedHostPresentationFrame('):text.index('void GS::processGIFPacket(')]
work = root / 'generated/scanout_stride_test'
work.mkdir(parents=True,exist_ok=True)
stub = r'''
#include <vector>
#include <mutex>
#include <cstdint>
#include <cstring>
#include <cassert>
#include <cstdio>
constexpr unsigned kHostFrameWidth=640;
struct GS {
 mutable std::mutex m_presentationMutex;
 bool m_hasHostPresentationFrame=true;
 std::vector<uint8_t> m_hostPresentationFrame;
 uint32_t m_hostPresentationWidth=0,m_hostPresentationHeight=0;
 uint32_t m_hostPresentationDisplayFbp=0,m_hostPresentationSourceFbp=0;
 bool m_hostPresentationUsedPreferred=false;
 bool copyLatchedHostPresentationFrame(std::vector<uint8_t>&,uint32_t&,uint32_t&,uint32_t*,uint32_t*,bool*)const;
};
'''
tests = r'''
int main(){
 for(auto spec : {std::vector<unsigned>{512,416,512,416}, {640,448,640,448},
                  {1280,448,1280,448},{1024,832,1024,832},{512,416,640,512}}){
  GS gs;gs.m_hostPresentationWidth=spec[0];gs.m_hostPresentationHeight=spec[1];
  auto &in=gs.m_hostPresentationFrame;in.resize(size_t(spec[2])*spec[3]*4);
  for(size_t i=0;i<in.size();++i)in[i]=uint8_t((i*13+i/4096)%251);
  std::vector<uint8_t> out;uint32_t w=0,h=0;
  assert(gs.copyLatchedHostPresentationFrame(out,w,h,nullptr,nullptr,nullptr));
  assert(w==spec[0] && h==spec[1] && out.size()==size_t(w)*h*4);
  for(unsigned y=0;y<h;++y)assert(!std::memcmp(out.data()+size_t(y)*w*4,in.data()+size_t(y)*spec[2]*4,size_t(w)*4));
 }
 GS bad;bad.m_hostPresentationWidth=512;bad.m_hostPresentationHeight=416;bad.m_hostPresentationFrame.resize(100);
 std::vector<uint8_t> out;uint32_t w=512,h=416;
 assert(!bad.copyLatchedHostPresentationFrame(out,w,h,nullptr,nullptr,nullptr));assert(out.empty() && w==0 && h==0);
 puts("GPT6: actual GS copy: native512x416,640x448,1280x448,padded CPU and truncated frame passed");
}
'''
(work / 'test.cpp').write_text(stub+method+tests)
subprocess.run(['clang-cl','/nologo','/std:c++20','/EHsc',str(work / 'test.cpp'),
                '/Fe:'+str(work / 'test.exe')],cwd=work,check=True)
subprocess.run([str(work / 'test.exe')],cwd=work,check=True)
