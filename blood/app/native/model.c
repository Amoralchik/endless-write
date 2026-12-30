/* llama.cpp, the separate program that runs models: finding it and its models, and starting it so that it never stays behind. */
#include "ew.h"
#include <bcrypt.h>
#include <io.h>
#include <share.h>
#include <shellapi.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#pragma comment(lib, "bcrypt.lib")
#pragma comment(lib, "ws2_32.lib")

static int there(const wchar_t *path) {
    DWORD a = GetFileAttributesW(path);
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

static const wchar_t *name_of(const wchar_t *path) {
    const wchar_t *a = wcsrchr(path, L'\\'), *b = wcsrchr(path, L'/');
    if (b && (!a || b > a)) a = b;
    return a ? a + 1 : path;
}

static int is_runtime(const wchar_t *path) {
    return (!_wcsicmp(name_of(path), L"llama-server.exe") || !_wcsicmp(name_of(path), L"llama.exe")) && there(path);
}

int32_t ew_is_runtime(const uint8_t *path, size_t n) {
    wchar_t *w = ew_wide(path, n);
    int32_t yes = w && is_runtime(w);
    free(w);
    return yes;
}

static int try_folder(const wchar_t *folder, const wchar_t *name, wchar_t *out) {
    if (!folder[0] || !((folder[1] == L':' && (folder[2] == L'\\' || folder[2] == L'/')) || (folder[0] == L'\\' && folder[1] == L'\\'))) return 0;
    if (_snwprintf(out, 1023, L"%ls\\%ls", folder, name) < 0) return 0;
    out[1023] = 0;
    return there(out);
}

/* In the folders below this one, the newest first. */
static int try_below(const wchar_t *parent, const wchar_t *name, wchar_t *out) {
    wchar_t pattern[1024], folder[1024], hit[1024];
    WIN32_FIND_DATAW f;
    FILETIME best = {0, 0};
    int found = 0;
    _snwprintf(pattern, 1023, L"%ls\\*", parent);
    pattern[1023] = 0;
    HANDLE h = FindFirstFileW(pattern, &f);
    if (h == INVALID_HANDLE_VALUE) return 0;
    do {
        if (!(f.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) || f.cFileName[0] == L'.') continue;
        if (_snwprintf(folder, 1023, L"%ls\\%ls", parent, f.cFileName) < 0) continue;
        folder[1023] = 0;
        if (!try_folder(folder, name, hit) || (found && CompareFileTime(&f.ftLastWriteTime, &best) <= 0)) continue;
        best = f.ftLastWriteTime;
        wcscpy(out, hit);
        found = 1;
    } while (FindNextFileW(h, &f));
    FindClose(h);
    return found;
}

/* The llama.cpp to use: the chosen one, or the first in the usual places. 0 when there is none. */
int64_t ew_runtime(const uint8_t *chosen, size_t n, uint8_t *out, size_t room) {
    static const wchar_t *names[] = {L"llama-server.exe", L"llama.exe"};
    static const wchar_t *places[] = {
        L"%LOCALAPPDATA%\\Microsoft\\WinGet\\Links", L"%USERPROFILE%\\scoop\\shims", L"%LOCALAPPDATA%\\Programs\\llama.cpp",
        L"%ProgramFiles%\\llama.cpp", L"C:\\llama.cpp", L"%USERPROFILE%\\llama.cpp",
        L"*%LOCALAPPDATA%\\hermes\\runtimes\\llamacpp", L"%USERPROFILE%\\.unsloth\\llama.cpp\\build\\bin\\Release"};
    wchar_t *w = ew_wide(chosen, n), path[1024] = L"", folder[1024];
    int found = 0;
    if (w && is_runtime(w)) { int64_t size = ew_give(w, -1, out, room); free(w); return size; }
    free(w);
    DWORD size = GetEnvironmentVariableW(L"PATH", NULL, 0);
    wchar_t *all = (wchar_t *)calloc((size_t)size + 1, sizeof(wchar_t));
    if (all) GetEnvironmentVariableW(L"PATH", all, size);
    for (int k = 0; k < 2 && !found; k++) {
        for (wchar_t *p = all; p && *p && !found;) {
            size_t length = wcscspn(p, L";");
            wchar_t *from = p, *to = p + length;
            while (from < to && (*from == L' ' || *from == L'"')) from++;
            while (to > from && (to[-1] == L' ' || to[-1] == L'"')) to--;
            if (to > from && to - from < 1000) {
                memcpy(folder, from, (size_t)(to - from) * sizeof(wchar_t));
                folder[to - from] = 0;
                found = try_folder(folder, names[k], path);
            }
            p += length + (p[length] != 0);
        }
        for (size_t i = 0; i < sizeof places / sizeof *places && !found; i++) {
            int below = places[i][0] == L'*';
            if (!ExpandEnvironmentStringsW(places[i] + below, folder, 1000)) continue;
            found = below ? try_below(folder, names[k], path) : try_folder(folder, names[k], path);
        }
    }
    free(all);
    return found ? ew_give(path, -1, out, room) : 0;
}

/* ---- Running it ---- */

static HANDLE child, job;

static int free_port(void) {
    WSADATA data;
    struct sockaddr_in at = {0};
    int size = sizeof at, port = 0;
    if (WSAStartup(MAKEWORD(2, 2), &data)) return 0;
    SOCKET s = socket(AF_INET, SOCK_STREAM, 0);
    at.sin_family = AF_INET;
    at.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    if (s != INVALID_SOCKET && !bind(s, (struct sockaddr *)&at, sizeof at) && !getsockname(s, (struct sockaddr *)&at, &size)) port = ntohs(at.sin_port);
    if (s != INVALID_SOCKET) closesocket(s);
    WSACleanup();
    return port;
}

void ew_model_stop(void) {
    if (!child) return;
    TerminateProcess(child, 0);
    WaitForSingleObject(child, 3000);
    CloseHandle(child);
    child = NULL;
}

int32_t ew_model_alive(void) { return child && WaitForSingleObject(child, 0) == WAIT_TIMEOUT; }

/* Starts it on a port of its own, only for this computer and only for who knows the secret. Gives the port and the secret
 * on two lines, or nothing. */
int64_t ew_model_start(const uint8_t *runtime, size_t n, const uint8_t *arguments, size_t m, uint8_t *out, size_t room) {
    ew_model_stop();
    int port = free_port();
    BYTE random[16];
    wchar_t secret[33], answer[64];
    wchar_t *program = ew_wide(runtime, n), *more = ew_wide(arguments, m), *line = NULL;
    int64_t size = 0;
    if (program && more && port && is_runtime(program) && !BCryptGenRandom(NULL, random, sizeof random, BCRYPT_USE_SYSTEM_PREFERRED_RNG)) {
        for (int i = 0; i < 16; i++) _snwprintf(secret + i * 2, 3, L"%02x", random[i]);
        size_t length = wcslen(program) + wcslen(more) + 100;
        line = (wchar_t *)calloc(length, sizeof(wchar_t));
    }
    if (line) {
        STARTUPINFOW si = {sizeof si};
        PROCESS_INFORMATION pi;
        _snwprintf(line, wcslen(program) + wcslen(more) + 99, L"\"%ls\" %ls%ls --host 127.0.0.1 --port %d", program,
                   _wcsicmp(name_of(program), L"llama.exe") ? L"" : L"serve ", more, port);
        /* Keeps web pages and other programs from asking it. In the environment, because command lines are visible. */
        SetEnvironmentVariableW(L"LLAMA_API_KEY", secret);
        BOOL ok = CreateProcessW(program, line, NULL, NULL, FALSE, CREATE_NO_WINDOW | CREATE_SUSPENDED, NULL, NULL, &si, &pi);
        SetEnvironmentVariableW(L"LLAMA_API_KEY", NULL);
        if (ok) {
            if (!job && (job = CreateJobObjectW(NULL, NULL))) {
                JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits = {0};
                limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE; /* Also after a crash. */
                SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof limits);
            }
            if (job) AssignProcessToJobObject(job, pi.hProcess);
            ResumeThread(pi.hThread);
            CloseHandle(pi.hThread);
            child = pi.hProcess;
            _snwprintf(answer, 63, L"%d\n%ls", port, secret);
            answer[63] = 0;
            size = ew_give(answer, -1, out, room);
        }
    }
    free(program);
    free(more);
    free(line);
    return size;
}

int64_t ew_processors(void) { return (int64_t)GetActiveProcessorCount(ALL_PROCESSOR_GROUPS); }

int64_t ew_memory(void) {
    MEMORYSTATUSEX m = {sizeof m};
    return GlobalMemoryStatusEx(&m) ? (int64_t)m.ullTotalPhys : 0;
}

/* 1 for the first program that asks with this name, until it ends. */
int32_t ew_alone(const uint8_t *name, size_t n) {
    wchar_t *w = ew_wide(name, n), full[128];
    if (!w) return 0;
    wsprintfW(full, L"Local\\%.100s", w);
    free(w);
    HANDLE only = CreateMutexW(NULL, TRUE, full);
    if (only && GetLastError() != ERROR_ALREADY_EXISTS) return 1;
    if (only) CloseHandle(only);
    return 0;
}

/* Whether such a program runs now. */
int32_t ew_held(const uint8_t *name, size_t n) {
    wchar_t *w = ew_wide(name, n), full[128];
    if (!w) return 0;
    wsprintfW(full, L"Local\\%.100s", w);
    free(w);
    HANDLE there = OpenMutexW(SYNCHRONIZE, FALSE, full);
    if (there) CloseHandle(there);
    return there != NULL;
}

/* ---- Models on the disk ---- */

typedef struct { FILE *f; int64_t size; int bad; } Reader;

static uint64_t number(Reader *r, int bytes) {
    uint64_t v = 0;
    if (r->bad || fread(&v, 1, (size_t)bytes, r->f) != (size_t)bytes) { r->bad = 1; return 0; }
    return v;
}

static void jump(Reader *r, uint64_t bytes) {
    char part[256];
    if (r->bad) return;
    if (bytes < sizeof part) { if (fread(part, 1, (size_t)bytes, r->f) != (size_t)bytes) r->bad = 1; return; }
    if (bytes > (uint64_t)r->size || _fseeki64(r->f, (int64_t)bytes, SEEK_CUR) || _ftelli64(r->f) > r->size) r->bad = 1;
}

static void skip(Reader *r, uint32_t type) {
    static const int widths[] = {1, 1, 2, 2, 4, 4, 4, 1, 0, 0, 8, 8, 8};
    if (type == 8) { jump(r, number(r, 8)); return; }
    if (type != 9) { if (type > 12) r->bad = 1; else jump(r, (uint64_t)widths[type]); return; }
    uint32_t inner = (uint32_t)number(r, 4);
    uint64_t count = number(r, 8);
    if (inner > 12 || inner == 9 || count > (uint64_t)r->size) r->bad = 1;
    else if (inner == 8) for (uint64_t i = 0; i < count && !r->bad; i++) jump(r, number(r, 8));
    else jump(r, count * (uint64_t)widths[inner]);
}

/* 0 when it does not write text, such as models for speech, pictures and search; 2 when it can also follow instructions,
 * because it says how to talk to it. Reads the description at the start. */
static int writes_text(const wchar_t *path) {
    Reader r = {_wfsopen(path, L"rb", _SH_DENYNO), 0, 0};
    int words = 0, search = 0, chat = 0;
    if (!r.f) return 0;
    r.size = _filelengthi64(_fileno(r.f));
    setvbuf(r.f, NULL, _IOFBF, 1 << 16);
    if (number(&r, 4) != 0x46554747 || number(&r, 4) < 2) r.bad = 1; /* "GGUF" */
    number(&r, 8);
    uint64_t count = number(&r, 8);
    for (uint64_t i = 0; i < count && i < 10000 && !r.bad && !chat; i++) {
        char key[1001];
        uint64_t length = number(&r, 8);
        if (length > 1000 || r.bad || fread(key, 1, (size_t)length, r.f) != (size_t)length) { r.bad = 1; break; }
        key[length] = 0;
        chat = !strcmp(key, "tokenizer.chat_template");
        words |= !strcmp(key, "tokenizer.ggml.tokens");
        search |= length >= 13 && !strcmp(key + length - 13, ".pooling_type");
        if (!chat) skip(&r, (uint32_t)number(&r, 4));
    }
    fclose(r.f);
    return chat ? 2 : !r.bad && words && !search;
}

typedef struct { wchar_t *own, *chosen[2], *out; size_t length, room; } Look;

static SRWLOCK list_lock = SRWLOCK_INIT;
static wchar_t *list; /* Of the last look around. */
static int looking;

static void add(Look *l, const wchar_t *path, const wchar_t *source, int own) {
    WIN32_FILE_ATTRIBUTE_DATA f;
    if (!GetFileAttributesExW(path, GetFileExInfoStandard, &f) || (f.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)) return;
    int64_t size = ((int64_t)f.nFileSizeHigh << 32) | f.nFileSizeLow;
    const wchar_t *name = name_of(path);
    if (!own && !size) {
        /* Hugging Face keeps links, and those have no size of their own. */
        HANDLE h = CreateFileW(path, 0, 7, NULL, OPEN_EXISTING, 0, NULL);
        LARGE_INTEGER real;
        if (h == INVALID_HANDLE_VALUE) return;
        if (GetFileSizeEx(h, &real)) size = real.QuadPart;
        CloseHandle(h);
    }
    /* Large models come in parts, and the first one stands for all. */
    const wchar_t *part = wcsstr(name, L"-of-0");
    if (part && (part - name < 6 || wcsncmp(part - 6, L"-00001", 6))) return;
    if (part) size = 0;
    wchar_t same[400];
    _snwprintf(same, 399, L"\t%ls\t%lld\t", name, (long long)size);
    same[399] = 0;
    if (l->out && wcsstr(l->out, path == l->chosen[0] || path == l->chosen[1] ? path : same)) return;
    int kind = writes_text(path);
    if (!kind) return;
    size_t need = l->length + wcslen(path) + 500;
    if (need > l->room) {
        wchar_t *more = (wchar_t *)realloc(l->out, need * 2 * sizeof(wchar_t));
        if (!more) return;
        l->out = more;
        l->room = need * 2;
    }
    int n = _snwprintf(l->out + l->length, l->room - l->length - 1, L"%ls\t%ls%ls%d\n", source, path, same, kind);
    if (n > 0) l->length += (size_t)n;
    l->out[l->length] = 0;
}

static void collect(Look *l, const wchar_t *folder, int depth, const wchar_t *source, int own) {
    wchar_t path[1024];
    WIN32_FIND_DATAW f;
    if (_snwprintf(path, 1023, L"%ls\\*", folder) < 0) return;
    path[1023] = 0;
    HANDLE h = FindFirstFileW(path, &f);
    if (h == INVALID_HANDLE_VALUE) return;
    do {
        size_t n = wcslen(f.cFileName);
        if (!wcscmp(f.cFileName, L".") || !wcscmp(f.cFileName, L"..") || _snwprintf(path, 1023, L"%ls\\%ls", folder, f.cFileName) < 0) continue;
        path[1023] = 0;
        if (f.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) { if (depth > 1) collect(l, path, depth - 1, source, own); }
        else if (n > 5 && !_wcsicmp(f.cFileName + n - 5, L".gguf")) add(l, path, source, own);
    } while (FindNextFileW(h, &f));
    FindClose(h);
}

static void place(Look *l, const wchar_t *variable, const wchar_t *below, const wchar_t *usual, const wchar_t *source) {
    wchar_t folder[1024] = L"";
    DWORD n = variable ? GetEnvironmentVariableW(variable, folder, 900) : 0;
    if (n > 0 && n < 900) wcscat(folder, below);
    else if (usual) ExpandEnvironmentStringsW(usual, folder, 1023);
    else return;
    collect(l, folder, 6, source, 0);
}

static void drop(Look *l) {
    free(l->own);
    free(l->chosen[0]);
    free(l->chosen[1]);
    free(l);
}

static DWORD WINAPI look(LPVOID arg) {
    Look *l = (Look *)arg;
    wchar_t none[2];
    collect(l, l->own, 1, L"Downloaded here", 1);
    if (GetEnvironmentVariableW(L"HF_HUB_CACHE", none, 2) || !GetEnvironmentVariableW(L"HF_HOME", none, 2)) place(l, L"HF_HUB_CACHE", L"", L"%USERPROFILE%\\.cache\\huggingface\\hub", L"Hugging Face");
    else place(l, L"HF_HOME", L"\\hub", NULL, L"Hugging Face");
    place(l, NULL, L"", L"%USERPROFILE%\\.lmstudio\\models", L"LM Studio");
    place(l, NULL, L"", L"%USERPROFILE%\\.cache\\lm-studio\\models", L"LM Studio");
    place(l, L"LLAMA_CACHE", L"", L"%LOCALAPPDATA%\\llama.cpp", L"llama.cpp");
    place(l, NULL, L"", L"%LOCALAPPDATA%\\EndlessWrite\\model", L"Endless Write");
    for (int i = 0; i < 2; i++) {
        for (wchar_t *p = l->chosen[i]; *p; p++) if (*p == L'/') *p = L'\\';
        if (l->chosen[i][0]) add(l, l->chosen[i], L"Chosen file", 0);
    }
    AcquireSRWLockExclusive(&list_lock);
    free(list);
    list = l->out;
    looking = 0;
    ReleaseSRWLockExclusive(&list_lock);
    drop(l);
    return 0;
}

/* Starts to look for models. The chosen files, for the next words and for rewriting, can be anywhere. */
void ew_models_look(const uint8_t *own, size_t n, const uint8_t *words, size_t m, const uint8_t *rewriting, size_t k) {
    AcquireSRWLockExclusive(&list_lock);
    if (!looking) {
        Look *l = (Look *)calloc(1, sizeof *l);
        HANDLE thread = NULL;
        if (l) {
            l->own = ew_wide(own, n);
            l->chosen[0] = ew_wide(words, m);
            l->chosen[1] = ew_wide(rewriting, k);
            if (l->own && l->chosen[0] && l->chosen[1]) {
                for (wchar_t *p = l->own; *p; p++) if (*p == L'/') *p = L'\\';
                thread = CreateThread(NULL, 0, look, l, 0, NULL);
            }
            if (thread) { CloseHandle(thread); looking = 1; }
            else drop(l);
        }
    }
    ReleaseSRWLockExclusive(&list_lock);
}

int32_t ew_models_looking(void) { return looking; }

/* Whether a file is a model that writes text: 0 when it is not, 2 when it can also follow instructions. */
int32_t ew_model_kind(const uint8_t *path, size_t n) {
    wchar_t *w = ew_wide(path, n);
    int32_t kind = w && there(w) ? writes_text(w) : 0;
    free(w);
    return kind;
}

/* What was found: where, path, name, size and kind on each line, with tabs between. */
int64_t ew_models(uint8_t *out, size_t room) {
    AcquireSRWLockShared(&list_lock);
    int64_t n = list ? ew_give(list, -1, out, room) : 0;
    ReleaseSRWLockShared(&list_lock);
    return n;
}

/* ---- Deleting a model ---- */

static int recycle(const wchar_t *path) {
    size_t n = wcslen(path);
    wchar_t *twice = (wchar_t *)calloc(n + 2, sizeof(wchar_t)); /* It is a list, and ends with an empty name. */
    if (!twice) return 0;
    wcscpy(twice, path);
    /* Windows asks when a file is too large for the Recycle Bin, and would be gone for good. */
    SHFILEOPSTRUCTW op = {GetActiveWindow(), FO_DELETE, twice, NULL, FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING};
    SHFileOperationW(&op);
    free(twice);
    return !there(path);
}

/* Hugging Face may keep a link here, and the file itself in a folder "blobs". Other links lead to files that are none of our business. */
static int recycle_model(const wchar_t *path) {
    wchar_t real[1024];
    WIN32_FIND_DATAW f;
    HANDLE h = FindFirstFileW(path, &f);
    if (h == INVALID_HANDLE_VALUE) return 0;
    FindClose(h);
    if (!(f.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) || f.dwReserved0 != IO_REPARSE_TAG_SYMLINK) return recycle(path);
    h = CreateFileW(path, 0, 7, NULL, OPEN_EXISTING, 0, NULL);
    if (h != INVALID_HANDLE_VALUE) {
        DWORD n = GetFinalPathNameByHandleW(h, real, 1024, 0);
        CloseHandle(h);
        if (n > 0 && n < 1024 && wcsstr(real, L"\\blobs\\") && !recycle(!wcsncmp(real, L"\\\\?\\", 4) && real[5] == L':' ? real + 4 : real)) return 0;
    }
    return DeleteFileW(path);
}

/* Moves a model to the Recycle Bin, with all its parts. 0 when it is still there. */
int32_t ew_model_delete(const uint8_t *path, size_t n) {
    wchar_t *w = ew_wide(path, n);
    int32_t ok = 0;
    if (w) {
        for (wchar_t *p = w; *p; p++) if (*p == L'/') *p = L'\\';
        ok = there(w) && recycle_model(w);
        wchar_t *part = wcsstr(name_of(w), L"-00001-of-");
        int parts = part ? _wtoi(part + 10) : 1;
        for (int i = 2; ok && i <= parts && i < 100000; i++) {
            wchar_t digits[6];
            _snwprintf(digits, 6, L"%05d", i);
            memcpy(part + 1, digits, 5 * sizeof(wchar_t));
            if (there(w)) ok = recycle_model(w);
        }
    }
    free(w);
    return ok;
}

/* ---- Saving a download, which is too large to keep in memory ---- */

static HANDLE file = INVALID_HANDLE_VALUE;
static BCRYPT_ALG_HANDLE sha;
static BCRYPT_HASH_HANDLE hash;

int32_t ew_save_start(const uint8_t *path, size_t n) {
    wchar_t *w = ew_wide(path, n);
    if (w) file = CreateFileW(w, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, 0, NULL);
    free(w);
    return file != INVALID_HANDLE_VALUE && !BCryptOpenAlgorithmProvider(&sha, BCRYPT_SHA256_ALGORITHM, NULL, 0) && !BCryptCreateHash(sha, &hash, NULL, 0, NULL, 0, 0);
}

int32_t ew_save_more(const uint8_t *data, size_t n) {
    DWORD done = 0;
    return !BCryptHashData(hash, (PUCHAR)data, (ULONG)n, 0) && WriteFile(file, data, (DWORD)n, &done, NULL) && done == n;
}

/* Closes the file and gives its SHA-256 in letters. */
int64_t ew_save_end(uint8_t *out, size_t room) {
    BYTE sum[32];
    wchar_t text[65] = L"";
    if (hash && !BCryptFinishHash(hash, sum, 32, 0)) for (int i = 0; i < 32; i++) _snwprintf(text + i * 2, 3, L"%02x", sum[i]);
    if (hash) BCryptDestroyHash(hash);
    if (sha) BCryptCloseAlgorithmProvider(sha, 0);
    if (file != INVALID_HANDLE_VALUE) CloseHandle(file);
    hash = NULL;
    sha = NULL;
    file = INVALID_HANDLE_VALUE;
    return ew_give(text, -1, out, room);
}
