/* Reading and replacing text in the app somebody writes in, with the usual copy and paste keys, because those work in
 * every app. The clipboard is put back afterwards. When what is said here differs from src/Passage.cs, that one is right. */
#include "ew.h"
#include <objbase.h>
#include <stdlib.h>
#include <string.h>

#define MINE 0x454E444C /* As in desk.c: our own hook leaves these keys alone. */

static HWND owner(void) {
    static HWND window;
    if (!window) window = CreateWindowExW(0, L"STATIC", L"", 0, 0, 0, 0, 0, HWND_MESSAGE, NULL, NULL, NULL);
    return window;
}

/* Other programs may wait for our answer about the clipboard, so plain sleeping is not enough. */
void ew_pause(int32_t milliseconds) {
    ULONGLONG end = GetTickCount64() + (ULONGLONG)milliseconds;
    do {
        MSG m;
        PeekMessageW(&m, NULL, 0, 0, PM_NOREMOVE | PM_QS_SENDMESSAGE);
        Sleep(5);
    } while (GetTickCount64() < end);
}

int64_t ew_foreground(void) { return (int64_t)(intptr_t)GetForegroundWindow(); }

/* Keys still held from the shortcut would turn Ctrl+C into something else. 0 when they stay down. */
int32_t ew_released(uint32_t vk) {
    const int keys[] = {VK_SHIFT, VK_CONTROL, VK_MENU, VK_LWIN, VK_RWIN, VK_RETURN, (int)vk};
    for (int i = 0; i < 150; i++) {
        int held = 0;
        for (int k = 0; k < 7; k++) held |= GetAsyncKeyState(keys[k]) < 0;
        if (!held) return 1;
        ew_pause(20);
    }
    return 0;
}

/* Goes back to a window and waits until its text box has the keyboard. */
int32_t ew_return(int64_t window) {
    HWND w = (HWND)(intptr_t)window;
    SetForegroundWindow(w);
    for (int i = 0; i < 50; i++) {
        if (GetForegroundWindow() == w && ew_focus()) { ew_pause(80); return 1; }
        ew_pause(20);
    }
    return 0;
}

static void add(INPUT *in, WORD vk, WORD scan, DWORD flags) {
    memset(in, 0, sizeof *in);
    in->type = INPUT_KEYBOARD;
    in->ki.wVk = vk;
    in->ki.wScan = scan;
    in->ki.dwFlags = flags;
    in->ki.dwExtraInfo = MINE;
}

/* 'A', 'C' and 'V' with Ctrl, or the Right key. */
void ew_press(uint32_t key) {
    INPUT in[4];
    int ctrl = key != VK_RIGHT, n = 0;
    WORD scan = key == 'C' ? 0x2E : key == 'A' ? 0x1E : key == 'V' ? 0x2F : 0x4D;
    if (ctrl) add(&in[n++], VK_CONTROL, 0x1D, 0);
    add(&in[n++], (WORD)key, scan, ctrl ? 0 : KEYEVENTF_EXTENDEDKEY);
    add(&in[n++], (WORD)key, scan, (ctrl ? 0 : KEYEVENTF_EXTENDEDKEY) | KEYEVENTF_KEYUP);
    if (ctrl) add(&in[n++], VK_CONTROL, 0x1D, KEYEVENTF_KEYUP);
    SendInput((UINT)n, in, sizeof(INPUT));
}

/* ---- Clipboard --------------------------------------------------------------------------------------- */

static int open_clipboard(void) {
    for (int i = 0; i < 10; i++) {
        if (OpenClipboard(owner())) return 1;
        ew_pause(30);
    }
    return 0;
}

static UINT hidden(void) { return RegisterClipboardFormatW(L"ExcludeClipboardContentFromMonitorProcessing"); }

/* Keeps what we pass through out of the Win+V history and other clipboard tools. The clipboard must be open. */
static void hide(void) {
    HGLOBAL none = GlobalAlloc(GMEM_MOVEABLE | GMEM_ZEROINIT, 4);
    if (none && !SetClipboardData(hidden(), none)) GlobalFree(none);
}

static HGLOBAL twin(HGLOBAL data) {
    SIZE_T size = GlobalSize(data);
    HGLOBAL copy = size ? GlobalAlloc(GMEM_MOVEABLE, size) : NULL;
    void *from = copy ? GlobalLock(data) : NULL, *to = from ? GlobalLock(copy) : NULL;
    if (to) memcpy(to, from, size);
    if (from) GlobalUnlock(data);
    if (to) { GlobalUnlock(copy); return copy; }
    if (copy) GlobalFree(copy);
    return NULL;
}

enum { KINDS = 5 };
static UINT kinds[KINDS];
static HGLOBAL saved[KINDS];

/* Remembers what is on the clipboard: text, formatted text, files or a picture. */
void ew_clip_save(void) {
    kinds[0] = CF_UNICODETEXT;
    kinds[1] = RegisterClipboardFormatW(L"Rich Text Format");
    kinds[2] = RegisterClipboardFormatW(L"HTML Format");
    kinds[3] = CF_HDROP;
    kinds[4] = CF_DIB;
    for (int i = 0; i < KINDS; i++) { if (saved[i]) GlobalFree(saved[i]); saved[i] = NULL; }
    if (!open_clipboard()) return;
    for (int i = 0; i < KINDS; i++) {
        HANDLE data = IsClipboardFormatAvailable(kinds[i]) ? GetClipboardData(kinds[i]) : NULL;
        if (data) saved[i] = twin(data);
    }
    CloseClipboard();
}

void ew_clip_restore(void) {
    if (!open_clipboard()) return;
    int any = 0;
    EmptyClipboard();
    for (int i = 0; i < KINDS; i++) {
        if (!saved[i]) continue;
        if (SetClipboardData(kinds[i], saved[i])) any = 1; else GlobalFree(saved[i]);
        saved[i] = NULL;
    }
    if (any) hide();
    CloseClipboard();
}

int32_t ew_clip_put(const uint8_t *text, size_t n, int32_t passing) {
    wchar_t *w = ew_wide(text, n);
    int32_t ok = 0;
    if (w && open_clipboard()) {
        SIZE_T size = (wcslen(w) + 1) * sizeof(wchar_t);
        HGLOBAL data = GlobalAlloc(GMEM_MOVEABLE, size);
        void *to = data ? GlobalLock(data) : NULL;
        if (to) {
            memcpy(to, w, size);
            GlobalUnlock(data);
            EmptyClipboard();
            ok = SetClipboardData(CF_UNICODETEXT, data) != NULL;
            if (ok && passing) hide();
        }
        if (data && !ok) GlobalFree(data);
        CloseClipboard();
    }
    free(w);
    return ok;
}

/* Presses Ctrl+C and gives what comes. 0 when nothing is selected, -1 when it could not be read. The text stays on the
 * clipboard, so a bigger buffer can ask for it with ew_clipboard. */
int64_t ew_copy(uint8_t *out, size_t room) {
    DWORD before = GetClipboardSequenceNumber();
    int failed = 0;
    ew_press('C');
    for (int i = 0; i < 25; i++) {
        ew_pause(20);
        /* While another program holds it, the app cannot copy. */
        if (GetClipboardSequenceNumber() == before) { failed |= GetOpenClipboardWindow() != NULL; continue; }
        ew_pause(30); /* Some apps clear it first and fill it a moment later. */
        if (!OpenClipboard(owner())) { failed = 1; continue; }
        HANDLE data = GetClipboardData(CF_UNICODETEXT);
        const wchar_t *text = data ? (const wchar_t *)GlobalLock(data) : NULL;
        int64_t length = text ? ew_give(text, -1, out, room) : 0;
        if (text) GlobalUnlock(data);
        CloseClipboard();
        if (length > 0) return length;
        failed = 0;
    }
    return failed ? -1 : 0;
}

/* ---- Our window ---------------------------------------------------------------------------------------- */

static HWND ours(const uint8_t *title, size_t n) {
    wchar_t *w = ew_wide(title, n);
    HWND window = NULL;
    while (w && (window = FindWindowExW(NULL, window, NULL, w))) {
        DWORD process;
        GetWindowThreadProcessId(window, &process);
        if (process == GetCurrentProcessId()) break;
    }
    free(w);
    return window;
}

/* Under the text, or above it when there is no room, in front of everything. `n`: x, y and height of the text. */
void ew_place(const uint8_t *title, size_t length, const int64_t *n, size_t count) {
    HWND window = ours(title, length);
    if (!window || count < 3) return;
    POINT at = {(LONG)n[0], (LONG)n[1]};
    MONITORINFO screen = {sizeof screen};
    RECT r;
    GetMonitorInfoW(MonitorFromPoint(at, MONITOR_DEFAULTTONEAREST), &screen);
    /* On the right screen first: its scale may change the size. */
    SetWindowPos(window, HWND_TOPMOST, at.x, at.y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    GetWindowRect(window, &r);
    LONG width = r.right - r.left, height = r.bottom - r.top;
    LONG x = at.x - 20, y = at.y + (LONG)n[2] + 8;
    if (x > screen.rcWork.right - width) x = screen.rcWork.right - width;
    if (x < screen.rcWork.left) x = screen.rcWork.left;
    if (y + height > screen.rcWork.bottom) y = at.y - 8 - height;
    if (y < screen.rcWork.top) y = max(screen.rcWork.top, screen.rcWork.bottom - height);
    SetWindowPos(window, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE);
    SetForegroundWindow(window);
}

void ew_show(const uint8_t *title, size_t n, int32_t on) {
    HWND window = ours(title, n);
    if (!window) return;
    ShowWindow(window, on ? SW_SHOW : SW_HIDE);
    if (on) SetForegroundWindow(window);
}

void ew_mouse(int64_t *n, size_t count) {
    POINT at = {0, 0};
    GetCursorPos(&at);
    if (count > 1) { n[0] = at.x; n[1] = at.y; }
}

/* Ends the program, also while another thread is busy. */
void ew_exit(void) { ExitProcess(0); }
