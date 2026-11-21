// One stack per thread of a running process (symbols from the PDB beside the exe); never writes target memory.
// Usage: dump_runner_threads <pid>
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <tlhelp32.h>
#include <dbghelp.h>
#include <cstdio>
#include <cstdlib>
#include <string>
#include <vector>

static unsigned walk(HANDLE process, HANDLE thread, DWORD64 *addresses, unsigned max)
{
    CONTEXT ctx{};
    ctx.ContextFlags = CONTEXT_FULL;
    if (!GetThreadContext(thread, &ctx))
        return 0;
    STACKFRAME64 frame{};
    frame.AddrPC.Offset = ctx.Rip;
    frame.AddrPC.Mode = AddrModeFlat;
    frame.AddrFrame.Offset = ctx.Rbp;
    frame.AddrFrame.Mode = AddrModeFlat;
    frame.AddrStack.Offset = ctx.Rsp;
    frame.AddrStack.Mode = AddrModeFlat;
    unsigned count = 0;
    while (count < max && StackWalk64(IMAGE_FILE_MACHINE_AMD64, process, thread, &frame, &ctx, nullptr,
                                      SymFunctionTableAccess64, SymGetModuleBase64, nullptr))
    {
        if (!frame.AddrPC.Offset)
            break;
        addresses[count++] = frame.AddrPC.Offset;
    }
    return count;
}

static unsigned safeWalk(HANDLE process, HANDLE thread, DWORD64 *addresses, unsigned max)
{
    __try
    {
        return walk(process, thread, addresses, max);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0;
    }
}

int main(int argc, char **argv)
{
    if (argc != 2)
        return 2;
    const DWORD pid = strtoul(argv[1], nullptr, 10);
    HANDLE process = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, FALSE, pid);
    if (!process)
    {
        std::printf("OpenProcess failed %lu\n", GetLastError());
        return 3;
    }
    SymSetOptions(SYMOPT_UNDNAME | SYMOPT_DEFERRED_LOADS | SYMOPT_FAIL_CRITICAL_ERRORS);
    if (!SymInitialize(process, nullptr, TRUE))
    {
        std::printf("SymInitialize failed %lu\n", GetLastError());
        return 4;
    }
    HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
    THREADENTRY32 te{sizeof(te)};
    std::vector<DWORD> threads;
    for (BOOL ok = Thread32First(snap, &te); ok; ok = Thread32Next(snap, &te))
        if (te.th32OwnerProcessID == pid)
            threads.push_back(te.th32ThreadID);
    CloseHandle(snap);
    for (DWORD tid : threads)
    {
        HANDLE thread = OpenThread(THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_QUERY_INFORMATION, FALSE, tid);
        if (!thread)
            continue;
        DWORD64 addresses[24] = {};
        unsigned count = 0;
        if (SuspendThread(thread) != DWORD(-1))
        {
            count = safeWalk(process, thread, addresses, 24);
            ResumeThread(thread);
        }
        PWSTR desc = nullptr;
        std::string name;
        if (SUCCEEDED(GetThreadDescription(thread, &desc)) && desc)
        {
            char buf[256] = {};
            WideCharToMultiByte(CP_UTF8, 0, desc, -1, buf, sizeof(buf) - 1, nullptr, nullptr);
            name = buf;
            LocalFree(desc);
        }
        std::printf("thread %lu %s\n", tid, name.c_str());
        for (unsigned i = 0; i < count; ++i)
        {
            alignas(SYMBOL_INFO) char storage[sizeof(SYMBOL_INFO) + 1024]{};
            auto *symbol = reinterpret_cast<SYMBOL_INFO *>(storage);
            symbol->SizeOfStruct = sizeof(SYMBOL_INFO);
            symbol->MaxNameLen = 1023;
            DWORD64 displacement = 0;
            if (SymFromAddr(process, addresses[i], &displacement, symbol))
                std::printf("    %s+0x%llx\n", symbol->Name, displacement);
            else
                std::printf("    0x%llx\n", addresses[i]);
        }
        CloseHandle(thread);
    }
    SymCleanup(process);
    CloseHandle(process);
    return 0;
}
