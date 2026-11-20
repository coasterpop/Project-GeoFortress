// Host log output off the game threads. stdout and stderr (the runner's logs: a file when redirected, else the
// console) are written synchronously by every fprintf; a write that meets a busy disk, a file scanner or a console
// can block the calling thread for milliseconds. The EE thread prints periodic reports (every 2 s and more), and a
// 10 ms block there makes its frame miss the VBlank (a repeated and a skipped picture, run 2026-11-19 cr4: the
// late frame's EE thread sat in fflush -> NtWriteFile). Both descriptors are re-pointed at pipes with a 4 MB buffer;
// one writer thread per pipe copies to the original handle. A print is then a copy into the pipe buffer.
// sfexaHostLogDrain() (main.cpp, before std::_Exit, and on an unhandled exception) waits until everything written
// has reached the original handle. PS2X_SYNC_LOG=1 keeps the direct writes.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#undef near
#undef far

#include <fcntl.h>
#include <io.h>

#include <atomic>
#include <cstdio>
#include <cstdlib>
#include <thread>

namespace
{
    struct Stream
    {
        HANDLE read = nullptr;
        HANDLE out = nullptr;
        std::atomic<uint64_t> written{0}; // bytes copied to `out`
        std::atomic<bool> busy{false};    // between a read returning and its copy finishing
    };
    Stream g_streams[2];
    std::atomic<bool> g_on{false};

    void writer(Stream *s)
    {
        SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
        static thread_local char buffer[1 << 16];
        for (;;)
        {
            DWORD got = 0;
            if (!ReadFile(s->read, buffer, sizeof(buffer), &got, nullptr) || got == 0)
                return;
            s->busy = true;
            for (DWORD at = 0; at < got;)
            {
                DWORD put = 0;
                if (!WriteFile(s->out, buffer + at, got - at, &put, nullptr) || put == 0)
                    break;
                at += put;
            }
            s->written += got;
            s->busy = false;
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

    struct Init
    {
        Init()
        {
            const char *e = std::getenv("PS2X_SYNC_LOG");
            if (e && *e == '1')
                return;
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
    if (!g_on)
        return;
    std::fflush(stdout);
    std::fflush(stderr);
    // Done when no pipe holds bytes and no writer is in the middle of a copy (2 s at most).
    // A writer marks itself busy just after its read returns: two clear looks 2 ms apart close that window.
    const DWORD start = GetTickCount();
    for (int clear = 0;;)
    {
        bool pending = false;
        for (Stream &s : g_streams)
        {
            if (!s.read)
                continue;
            DWORD avail = 0;
            if (PeekNamedPipe(s.read, nullptr, 0, nullptr, &avail, nullptr) && avail)
                pending = true;
            if (s.busy)
                pending = true;
        }
        clear = pending ? 0 : clear + 1;
        if (clear >= 2 || GetTickCount() - start > 2000u)
            return;
        Sleep(2);
    }
}

namespace
{
    LONG WINAPI onUnhandled(EXCEPTION_POINTERS *info)
    {
        sfexaHostLogDrain();
        return g_previousFilter ? g_previousFilter(info) : EXCEPTION_CONTINUE_SEARCH;
    }
}
