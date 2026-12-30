/* HTTP and HTTPS through Windows, one thread for each request. Blood asks now and then what has arrived, so nothing
 * here ever waits for the network on its threads. Redirects are not followed, because a request may carry an API key,
 * unless the method starts with a plus. */
#include "ew.h"
#include <winhttp.h>
#include <stdlib.h>
#include <string.h>

enum { JOBS = 16, FULL = 4 << 20 };

typedef struct {
    SRWLOCK lock;
    int used, stop, state; /* 0 on its way, 1 all there, -1 no connection. */
    unsigned turn;
    int64_t status, length, got;
    wchar_t *method, *address, *headers;
    uint8_t *body, *data;
    size_t body_size, size, room;
} Job;

static Job jobs[JOBS];
static SRWLOCK gate = SRWLOCK_INIT;
static CONDITION_VARIABLE over = CONDITION_VARIABLE_INIT;

static void clear(Job *j) {
    free(j->method);
    free(j->address);
    if (j->headers) SecureZeroMemory(j->headers, wcslen(j->headers) * sizeof(wchar_t));
    free(j->headers);
    free(j->body);
    j->method = j->address = j->headers = NULL;
    j->body = NULL;
}

static int put(Job *j, const uint8_t *data, size_t n) {
    for (;;) {
        AcquireSRWLockExclusive(&j->lock);
        if (j->stop) { ReleaseSRWLockExclusive(&j->lock); return 0; }
        if (j->size < FULL) break;
        ReleaseSRWLockExclusive(&j->lock);
        Sleep(20); /* Wait until it is read. */
    }
    if (j->size + n > j->room) {
        size_t room = (j->size + n) * 2;
        uint8_t *more = (uint8_t *)realloc(j->data, room);
        if (!more) { ReleaseSRWLockExclusive(&j->lock); return 0; }
        j->data = more;
        j->room = room;
    }
    memcpy(j->data + j->size, data, n);
    j->size += n;
    j->got += (int64_t)n;
    ReleaseSRWLockExclusive(&j->lock);
    return 1;
}

static DWORD WINAPI work(LPVOID arg) {
    Job *j = (Job *)arg;
    wchar_t host[256] = L"", path[2048] = L"";
    URL_COMPONENTS url = {sizeof url};
    HINTERNET session = NULL, connection = NULL, request = NULL;
    uint8_t *chunk = (uint8_t *)malloc(65536);
    int ok = 0;
    url.lpszHostName = host;
    url.dwHostNameLength = 256;
    url.lpszUrlPath = path;
    url.dwUrlPathLength = 2048;
    if (chunk && WinHttpCrackUrl(j->address, 0, 0, &url)) {
        DWORD never = WINHTTP_OPTION_REDIRECT_POLICY_NEVER, status = 0, size = sizeof status, length = 0, part = sizeof length, n = 0;
        int follow = j->method[0] == L'+';
        /* Text for a model on this computer must not go through a proxy, which is another computer. */
        int here = !_wcsicmp(host, L"localhost") || !wcsncmp(host, L"127.", 4) || !wcscmp(host, L"[::1]") || !wcscmp(host, L"::1");
        session = WinHttpOpen(L"EndlessWrite", here ? WINHTTP_ACCESS_TYPE_NO_PROXY : WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
        if (session) WinHttpSetTimeouts(session, 15000, 15000, 30000, 300000);
        connection = session ? WinHttpConnect(session, host, url.nPort, 0) : NULL;
        request = connection ? WinHttpOpenRequest(connection, j->method + follow, path, NULL, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, url.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0) : NULL;
        if (request && (follow || WinHttpSetOption(request, WINHTTP_OPTION_REDIRECT_POLICY, &never, sizeof never))
            && WinHttpSendRequest(request, j->headers[0] ? j->headers : WINHTTP_NO_ADDITIONAL_HEADERS, (DWORD)-1L, j->body, (DWORD)j->body_size, (DWORD)j->body_size, 0)
            && WinHttpReceiveResponse(request, NULL)
            && WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX)) {
            if (!WinHttpQueryHeaders(request, WINHTTP_QUERY_CONTENT_LENGTH | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &length, &part, WINHTTP_NO_HEADER_INDEX)) length = 0;
            AcquireSRWLockExclusive(&j->lock);
            j->status = status;
            j->length = length;
            ReleaseSRWLockExclusive(&j->lock);
            while ((ok = WinHttpReadData(request, chunk, 65536, &n)) && n > 0) if (!put(j, chunk, n)) { ok = 0; break; }
        }
    }
    if (request) WinHttpCloseHandle(request);
    if (connection) WinHttpCloseHandle(connection);
    if (session) WinHttpCloseHandle(session);
    free(chunk);
    AcquireSRWLockExclusive(&gate);
    AcquireSRWLockExclusive(&j->lock);
    clear(j);
    j->state = ok ? 1 : -1;
    if (j->stop) { /* Nobody will ask for it any more. */
        free(j->data);
        j->data = NULL;
        j->used = 0;
    }
    ReleaseSRWLockExclusive(&j->lock);
    ReleaseSRWLockExclusive(&gate);
    WakeAllConditionVariable(&over);
    return 0;
}

static wchar_t *wide(const uint8_t *s, size_t n) { return ew_wide(s, n); }

/* Starts a request. Each header ends with "\r\n". Answers a number for it, or 0 when there are too many. */
int64_t ew_http(const uint8_t *method, size_t m, const uint8_t *address, size_t a, const uint8_t *headers, size_t h, const uint8_t *body, size_t b) {
    int64_t id = 0;
    AcquireSRWLockExclusive(&gate);
    for (int i = 0; i < JOBS && !id; i++) {
        Job *j = &jobs[i];
        if (j->used) continue;
        unsigned turn = j->turn + 1;
        memset(j, 0, sizeof *j);
        InitializeSRWLock(&j->lock);
        j->turn = turn;
        j->method = wide(method, m);
        j->address = wide(address, a);
        j->headers = wide(headers, h);
        j->body = (uint8_t *)malloc(b ? b : 1);
        if (j->method && j->address && j->headers && j->body) {
            memcpy(j->body, body, b);
            j->body_size = b;
            j->used = 1;
            HANDLE thread = CreateThread(NULL, 0, work, j, 0, NULL);
            if (thread) {
                CloseHandle(thread);
                id = (int64_t)turn * JOBS + i + 1;
            } else j->used = 0;
        }
        if (!id) { clear(j); break; }
    }
    ReleaseSRWLockExclusive(&gate);
    return id;
}

static Job *find(int64_t id) {
    if (id <= 0) return NULL;
    Job *j = &jobs[(id - 1) % JOBS];
    return j->used && !j->stop && j->turn == (unsigned)((id - 1) / JOBS) ? j : NULL;
}

/* Takes what has arrived. n: 0 on its way, 1 finished or -1 failed; the status; the whole length if known; how much
 * came so far. Once it is over and everything was taken, the number is no longer valid. */
int64_t ew_http_take(int64_t id, int64_t *n, size_t count, uint8_t *out, size_t room) {
    size_t taken = 0;
    if (count < 4) return 0;
    AcquireSRWLockExclusive(&gate);
    Job *j = find(id);
    if (!j) n[0] = -1, n[1] = n[2] = n[3] = 0;
    else {
        AcquireSRWLockExclusive(&j->lock);
        taken = j->size < room ? j->size : room;
        if (taken) {
            memcpy(out, j->data, taken);
            memmove(j->data, j->data + taken, j->size - taken);
            j->size -= taken;
        }
        n[0] = j->size ? 0 : j->state;
        n[1] = j->status;
        n[2] = j->length;
        n[3] = j->got;
        if (n[0]) {
            free(j->data);
            j->data = NULL;
            j->used = 0;
        }
        ReleaseSRWLockExclusive(&j->lock);
    }
    ReleaseSRWLockExclusive(&gate);
    return (int64_t)taken;
}

/* Waits until a request is over, or for so many milliseconds. */
void ew_http_wait(int64_t id, int32_t milliseconds) {
    ULONGLONG end = GetTickCount64() + (ULONGLONG)(milliseconds > 0 ? milliseconds : 0), now;
    AcquireSRWLockExclusive(&gate);
    for (Job *j = find(id); j && !j->state && (now = GetTickCount64()) < end; j = find(id))
        if (!SleepConditionVariableSRW(&over, &gate, (DWORD)(end - now), 0)) break;
    ReleaseSRWLockExclusive(&gate);
}

void ew_http_stop(int64_t id) {
    AcquireSRWLockExclusive(&gate);
    Job *j = find(id);
    if (j) {
        AcquireSRWLockExclusive(&j->lock);
        j->stop = 1;
        if (j->state) { /* The thread is gone already. */
            free(j->data);
            j->data = NULL;
            j->used = 0;
        }
        ReleaseSRWLockExclusive(&j->lock);
    }
    ReleaseSRWLockExclusive(&gate);
}
