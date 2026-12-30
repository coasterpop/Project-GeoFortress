// Host log output off the game threads. stdout and stderr (the runner's logs: a file when redirected, else the
// console) are written synchronously by every fprintf; a write that meets a busy disk, a file scanner or a console
// can block the calling thread for milliseconds. The EE thread prints periodic reports (every 2 s and more), and a
// 10 ms block there makes its frame miss the VBlank (a repeated and a skipped picture, run 2026-11-19 cr4: the
// late frame's EE thread sat in fflush -> NtWriteFile). Both descriptors are re-pointed at pipes with a 4 MB buffer;
// one writer thread per pipe copies to the original handle. A print is then a copy into the pipe buffer.
// sfexaHostLogDrain() (main.cpp before the process ends, on an unhandled exception, the exit watchdog) points stdout
// and stderr back at their original handles, which closes the pipes' write ends: each writer copies what is left,
// reads end-of-pipe and exits, and the drain waits for that (2 s at most). It used to poll PeekNamedPipe on the read
// end, but that call queues behind the writer's synchronous ReadFile on the same handle and returned only when some
// thread printed again: the exit took ~5 s (the next periodic report) or never ended (owner run 2026-11-21 060457).
// PS2X_SYNC_LOG=1 keeps the direct writes.
//
// Exit: sfexaShutdownStep() stamps each step after the window closes ("[exit] <step> at <ms>"); the first stamp starts
// a watchdog that, 20 s later, prints every other thread's stack ("[exit:hang]") and ends the process.
// sfexaHostExit() ends the process with TerminateProcess after the drain: std::_Exit's ExitProcess would run every
// DLL's process-detach (graphics and audio drivers) after killing their threads wherever they were.
#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#undef near
#undef far

#include <dbghelp.h>
#include <fcntl.h>
#include <io.h>
#include <tlhelp32.h>
#pragma comment(lib, "dbghelp.lib")

#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <thread>

namespace
{
    struct Stream
    {
        HANDLE read = nullptr;
        HANDLE out = nullptr;
        HANDLE done = nullptr; // set when the writer has read end-of-pipe and copied everything
        int fd = -1;
        DWORD stdId = 0;
    };
    Stream g_streams[2];
    std::atomic<bool> g_on{false};
    std::atomic<bool> g_drained{false};

    void writer(Stream *s)
    {
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
        static thread_local char buffer[1 << 16];
        for (;;)
        {
            DWORD got = 0;
            if (!ReadFile(s->read, buffer, sizeof(buffer), &got, nullptr) || got == 0)
            {
                SetEvent(s->done);
                return;
            }
            for (DWORD at = 0; at < got;)
            {
                DWORD put = 0;
                if (!WriteFile(s->out, buffer + at, got - at, &put, nullptr) || put == 0)
                    break;
                at += put;
            }
        }
    }

    bool redirect(int fd, FILE *file, DWORD stdId, Stream &s)
    {
        const HANDLE original = reinterpret_cast<HANDLE>(_get_osfhandle(fd));
        if (original == INVALID_HANDLE_VALUE || original == nullptr)
            return false;
        // The writer keeps its own handle to the original target; fd and the Win32 std handle move to the pipe.
        if (!DuplicateHandle(GetCurrentProcess(), original, GetCurrentProcess(), &s.out, 0, FALSE, DUPLICATE_SAME_ACCESS))
            return false;
        HANDLE writeEnd = nullptr;
        if (!CreatePipe(&s.read, &writeEnd, nullptr, 4u << 20))
            return false;
        s.done = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        s.fd = fd;
        s.stdId = stdId;
        std::fflush(file);
        const int mode = _setmode(fd, _O_BINARY);
        const int pipeFd = _open_osfhandle(reinterpret_cast<intptr_t>(writeEnd), _O_WRONLY);
        if (pipeFd < 0 || _dup2(pipeFd, fd) != 0)
        {
            if (mode != -1)
                _setmode(fd, mode);
            return false;
        }
        _close(pipeFd);
        if (mode != -1)
            _setmode(fd, mode);
        SetStdHandle(stdId, reinterpret_cast<HANDLE>(_get_osfhandle(fd)));
        std::thread(writer, &s).detach();
        return true;
    }

    LPTOP_LEVEL_EXCEPTION_FILTER g_previousFilter = nullptr;
    LONG WINAPI onUnhandled(EXCEPTION_POINTERS *info);
    BOOL WINAPI onConsoleCtrl(DWORD ctrlType);

    struct Init
    {
        Init()
        {
            SetConsoleCtrlHandler(onConsoleCtrl, TRUE);
            const bool out = redirect(1, stdout, STD_OUTPUT_HANDLE, g_streams[0]);
            const bool err = redirect(2, stderr, STD_ERROR_HANDLE, g_streams[1]);
            g_on = out || err;
            if (g_on)
                g_previousFilter = SetUnhandledExceptionFilter(onUnhandled);
        }
    };
    Init g_init;
}

void sfexaHostLogDrain()
{
    if (!g_on || g_drained.exchange(true))
        return;
    std::fflush(stdout);
    std::fflush(stderr);
    // The descriptor's handle was the pipe's only write end: pointing it at (a copy of) the original target closes
    // it, so later prints go straight out and the writer reaches end-of-pipe after the bytes still in the pipe.
    HANDLE waits[2];
    DWORD count = 0;
    for (Stream &s : g_streams)
    {
        if (!s.read || s.fd < 0)
            continue;
        HANDLE direct = nullptr;
        if (!DuplicateHandle(GetCurrentProcess(), s.out, GetCurrentProcess(), &direct, 0, FALSE, DUPLICATE_SAME_ACCESS))
            continue;
        const int directFd = _open_osfhandle(reinterpret_cast<intptr_t>(direct), _O_WRONLY | _O_TEXT);
        if (directFd < 0)
        {
            CloseHandle(direct);
            continue;
        }
        if (_dup2(directFd, s.fd) == 0)
        {
            SetStdHandle(s.stdId, reinterpret_cast<HANDLE>(_get_osfhandle(s.fd)));
            if (s.done)
                waits[count++] = s.done;
        }
        _close(directFd);
    }
    if (count)
        WaitForMultipleObjects(count, waits, TRUE, 2000);
}

namespace
{
    LONG WINAPI onUnhandled(EXCEPTION_POINTERS *info)
    {
        sfexaHostLogDrain();
        return g_previousFilter ? g_previousFilter(info) : EXCEPTION_CONTINUE_SEARCH;
    }

    std::atomic<int64_t> g_shutdownStartMs{0};

    int64_t nowMs()
    {
        return std::chrono::duration_cast<std::chrono::milliseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
    }

    unsigned walkThread(HANDLE process, HANDLE thread, DWORD64 *addresses, unsigned max)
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

    unsigned safeWalkThread(HANDLE process, HANDLE thread, DWORD64 *addresses, unsigned max)
    {
        __try
        {
            return walkThread(process, thread, addresses, max);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            return 0;
        }
    }

    // Every other thread's stack to stderr (symbols from the PDB beside the exe).
    void dumpThreads()
    {
        const HANDLE process = GetCurrentProcess();
        SymSetOptions(SYMOPT_UNDNAME | SYMOPT_DEFERRED_LOADS | SYMOPT_FAIL_CRITICAL_ERRORS);
        const bool symbols = SymInitialize(process, nullptr, TRUE) != FALSE;
        const HANDLE snap = CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0);
        THREADENTRY32 te{};
        te.dwSize = sizeof(te);
        for (BOOL ok = Thread32First(snap, &te); ok; ok = Thread32Next(snap, &te))
        {
            if (te.th32OwnerProcessID != GetCurrentProcessId() || te.th32ThreadID == GetCurrentThreadId())
                continue;
            const HANDLE thread = OpenThread(THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_QUERY_INFORMATION, FALSE,
                                             te.th32ThreadID);
            if (!thread)
                continue;
            DWORD64 addresses[24] = {};
            unsigned count = 0;
            if (SuspendThread(thread) != DWORD(-1))
            {
                count = safeWalkThread(process, thread, addresses, 24);
                ResumeThread(thread);
            }
            char name[128] = {};
            PWSTR desc = nullptr;
            if (SUCCEEDED(GetThreadDescription(thread, &desc)) && desc)
            {
                WideCharToMultiByte(CP_UTF8, 0, desc, -1, name, sizeof(name) - 1, nullptr, nullptr);
                LocalFree(desc);
            }
            std::fprintf(stderr, "[exit:hang] thread %lu %s%c", te.th32ThreadID, name, 10);
            for (unsigned i = 0; i < count; ++i)
            {
                alignas(SYMBOL_INFO) char storage[sizeof(SYMBOL_INFO) + 512]{};
                auto *symbol = reinterpret_cast<SYMBOL_INFO *>(storage);
                symbol->SizeOfStruct = sizeof(SYMBOL_INFO);
                symbol->MaxNameLen = 511;
                DWORD64 displacement = 0;
                if (symbols && SymFromAddr(process, addresses[i], &displacement, symbol))
                    std::fprintf(stderr, "[exit:hang]     %s+0x%llx%c", symbol->Name, (unsigned long long)displacement, 10);
                else
                    std::fprintf(stderr, "[exit:hang]     0x%llx%c", (unsigned long long)addresses[i], 10);
            }
            CloseHandle(thread);
        }
        if (snap != INVALID_HANDLE_VALUE)
            CloseHandle(snap);
        if (symbols)
            SymCleanup(process);
    }

    void watchdog()
    {
        Sleep(8000);
        std::fprintf(stderr, "[exit:hang] still running %lld ms after the window closed; thread stacks follow%c",
                     (long long)(nowMs() - g_shutdownStartMs.load()), 10);
        dumpThreads();
        sfexaHostLogDrain();
        TerminateProcess(GetCurrentProcess(), 3);
    }

    BOOL WINAPI onConsoleCtrl(DWORD ctrlType)
    {
        switch (ctrlType)
        {
        case CTRL_C_EVENT:
        case CTRL_BREAK_EVENT:
        case CTRL_CLOSE_EVENT:
        case CTRL_LOGOFF_EVENT:
        case CTRL_SHUTDOWN_EVENT:
            sfexaHostLogDrain();
            TerminateProcess(GetCurrentProcess(), 0);
            return TRUE;
        default:
            return FALSE;
        }
    }
}

void sfexaShutdownStep(const char *what)
{
    int64_t expected = 0;
    const int64_t now = nowMs();
    if (g_shutdownStartMs.compare_exchange_strong(expected, now))
        std::thread(watchdog).detach();
    std::fprintf(stderr, "[exit] %s at %lld ms%c", what, (long long)(now - g_shutdownStartMs.load()), 10);
}

[[noreturn]] void sfexaHostExit(int code)
{
    sfexaShutdownStep("process end");
    std::fflush(stdout);
    std::fflush(stderr);
    sfexaHostLogDrain();
    TerminateProcess(GetCurrentProcess(), static_cast<UINT>(code));
    std::_Exit(code);
}
#else
#include <atomic>
#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <thread>
#include <unistd.h>

namespace
{
    struct PosixStream
    {
        int readFd = -1;
        int outFd = -1;
        int targetFd = -1;
        std::atomic<bool> done{false};
    };
    PosixStream g_streams[2];
    std::atomic<bool> g_on{false};
    std::atomic<bool> g_drained{false};
    std::atomic<int64_t> g_shutdownStartMs{0};

    int64_t nowMs()
    {
        return std::chrono::duration_cast<std::chrono::milliseconds>(
                   std::chrono::steady_clock::now().time_since_epoch())
            .count();
    }

    void writer(PosixStream *s)
    {
        char buffer[1 << 16];
        for (;;)
        {
            const ssize_t got = ::read(s->readFd, buffer, sizeof(buffer));
            if (got <= 0)
            {
                s->done.store(true, std::memory_order_release);
                return;
            }
            for (ssize_t at = 0; at < got;)
            {
                const ssize_t put = ::write(s->outFd, buffer + at, static_cast<size_t>(got - at));
                if (put <= 0)
                    break;
                at += put;
            }
        }
    }

    bool redirect(int fd, FILE *file, PosixStream &s)
    {
        const int orig = ::dup(fd);
        if (orig < 0)
            return false;
        int fds[2] = {-1, -1};
        if (::pipe(fds) != 0)
        {
            ::close(orig);
            return false;
        }
        std::fflush(file);
        if (::dup2(fds[1], fd) < 0)
        {
            ::close(fds[0]);
            ::close(fds[1]);
            ::close(orig);
            return false;
        }
        ::close(fds[1]);
        s.readFd = fds[0];
        s.outFd = orig;
        s.targetFd = fd;
        s.done.store(false, std::memory_order_relaxed);
        std::thread(writer, &s).detach();
        return true;
    }

    struct Init
    {
        Init()
        {
            const bool out = redirect(STDOUT_FILENO, stdout, g_streams[0]);
            const bool err = redirect(STDERR_FILENO, stderr, g_streams[1]);
            g_on = out || err;
        }
    };
    Init g_init;

    void watchdog()
    {
        std::this_thread::sleep_for(std::chrono::seconds(8));
        std::fprintf(stderr, "[exit:hang] still running %lld ms after the window closed\n",
                     (long long)(nowMs() - g_shutdownStartMs.load()));
        std::fflush(stderr);
        ::_exit(3);
    }
}

void sfexaHostLogDrain()
{
    if (!g_on.load(std::memory_order_acquire) || g_drained.exchange(true))
        return;
    std::fflush(stdout);
    std::fflush(stderr);
    for (auto &s : g_streams)
    {
        if (s.outFd >= 0 && s.targetFd >= 0)
            ::dup2(s.outFd, s.targetFd);
    }
    const auto deadline = std::chrono::steady_clock::now() + std::chrono::seconds(2);
    for (auto &s : g_streams)
    {
        if (s.readFd < 0)
            continue;
        while (!s.done.load(std::memory_order_acquire) && std::chrono::steady_clock::now() < deadline)
            std::this_thread::sleep_for(std::chrono::milliseconds(5));
        ::close(s.readFd);
        s.readFd = -1;
    }
}

void sfexaShutdownStep(const char *what)
{
    int64_t expected = 0;
    const int64_t now = nowMs();
    if (g_shutdownStartMs.compare_exchange_strong(expected, now))
        std::thread(watchdog).detach();
    std::fprintf(stderr, "[exit] %s at %lld ms\n", what, (long long)(now - g_shutdownStartMs.load()));
}

[[noreturn]] void sfexaHostExit(int code)
{
    sfexaShutdownStep("process end");
    std::fflush(stdout);
    std::fflush(stderr);
    sfexaHostLogDrain();
    ::_exit(code);
}
#endif
