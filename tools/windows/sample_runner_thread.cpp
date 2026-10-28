// GPT6: bounded external host-thread stack sampling; never writes target memory.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <dbghelp.h>
#include <cstdio>
#include <cstdlib>
#include <map>
#include <array>
#include <string>
#include <vector>
#include <algorithm>
static unsigned walk(HANDLE process,HANDLE thread,std::array<DWORD64,12> &addresses) {
    CONTEXT ctx{};ctx.ContextFlags=CONTEXT_FULL;
    if(!GetThreadContext(thread,&ctx))return 0;
    STACKFRAME64 frame{};
    frame.AddrPC.Offset=ctx.Rip;frame.AddrPC.Mode=AddrModeFlat;
    frame.AddrFrame.Offset=ctx.Rbp;frame.AddrFrame.Mode=AddrModeFlat;
    frame.AddrStack.Offset=ctx.Rsp;frame.AddrStack.Mode=AddrModeFlat;
    unsigned count=0;addresses[count++]=ctx.Rip;
    while(count<addresses.size() && StackWalk64(IMAGE_FILE_MACHINE_AMD64,process,thread,&frame,&ctx,
          nullptr,SymFunctionTableAccess64,SymGetModuleBase64,nullptr)) {
        if(!frame.AddrPC.Offset)break;
        addresses[count++]=frame.AddrPC.Offset;
    }
    return count;
}
static unsigned safeWalk(HANDLE process,HANDLE thread,std::array<DWORD64,12> &addresses) {
    __try {return walk(process,thread,addresses);}
    __except(EXCEPTION_EXECUTE_HANDLER) {return 0;}
}
int main(int argc,char **argv) {
    if(argc!=3)return 2;
    HANDLE process=OpenProcess(PROCESS_QUERY_INFORMATION|PROCESS_VM_READ,FALSE,strtoul(argv[1],nullptr,10));
    HANDLE thread=OpenThread(THREAD_SUSPEND_RESUME|THREAD_GET_CONTEXT|THREAD_QUERY_INFORMATION,FALSE,strtoul(argv[2],nullptr,10));
    if(!process || !thread){std::printf("Open failed %lu\n",GetLastError());return 3;}
    if(GetProcessIdOfThread(thread)!=GetProcessId(process)){std::puts("Thread owner mismatch");return 4;}
    SymSetOptions(SYMOPT_UNDNAME|SYMOPT_DEFERRED_LOADS|SYMOPT_FAIL_CRITICAL_ERRORS);
    if(!SymInitialize(process,nullptr,TRUE)){std::printf("Symbols failed %lu\n",GetLastError());return 5;}
    std::map<std::string,unsigned> counts;
    for(unsigned sample=0;sample<30;++sample) {
        std::array<DWORD64,12> addresses{};unsigned count=0;
        if(SuspendThread(thread)==DWORD(-1))break;
        count=safeWalk(process,thread,addresses);
        if(ResumeThread(thread)==DWORD(-1)){std::printf("Resume failed %lu\n",GetLastError());return 6;}
        std::string path;
        for(unsigned i=0;i<count;++i) {
            alignas(SYMBOL_INFO) char storage[sizeof(SYMBOL_INFO)+2048]{};
            auto *symbol=reinterpret_cast<SYMBOL_INFO*>(storage);
            symbol->SizeOfStruct=sizeof(SYMBOL_INFO);symbol->MaxNameLen=2047;
            DWORD64 displacement=0;
            char fallback[32];std::snprintf(fallback,sizeof(fallback),"0x%llx",addresses[i]);
            if(i)path+=" <- ";
            path+=SymFromAddr(process,addresses[i],&displacement,symbol) ? symbol->Name : fallback;
        }
        ++counts[path.empty()?"unavailable":path];Sleep(100);
    }
    SymCleanup(process);CloseHandle(thread);CloseHandle(process);
    std::vector<std::pair<std::string,unsigned>> sorted(counts.begin(),counts.end());
    std::sort(sorted.begin(),sorted.end(),[](const auto&a,const auto&b){return a.second>b.second;});
    for(const auto &row:sorted)std::printf("%u/30 %s\n",row.second,row.first.c_str());
}
