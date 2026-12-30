/* What the windows need from Windows: file dialogs, the keys that are held down, the time, the title bar. */
#include "ew.h"
#include <commdlg.h>
#include <dwmapi.h>
#include <stdlib.h>
#include <string.h>

/* "2026-12-26 02-27-50" */
int64_t ew_date(uint8_t *out, size_t room) {
    wchar_t text[32];
    SYSTEMTIME t;
    GetLocalTime(&t);
    wsprintfW(text, L"%04d-%02d-%02d %02d-%02d-%02d", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
    return ew_give(text, -1, out, room);
}

int64_t ew_ticks(void) { return (int64_t)GetTickCount64(); }

/* Asks where to save a file, or which one to open. `kinds` is a name and a pattern, such as "Backup|*.json", in pairs.
 * 0 when the user changed their mind. */
int64_t ew_ask_file(int32_t save, const uint8_t *name, size_t n, const uint8_t *kinds, size_t k, uint8_t *out, size_t room) {
    wchar_t *start = ew_wide(name, n), *filter = (wchar_t *)calloc(k + 2, sizeof(wchar_t)), *list = ew_wide(kinds, k), path[2048] = L"";
    int64_t length = 0;
    if (start && filter && list) {
        for (size_t i = 0; list[i]; i++) filter[i] = list[i] == L'|' ? 0 : list[i];
        OPENFILENAMEW ask = {sizeof ask};
        lstrcpynW(path, start, 2048);
        ask.hwndOwner = GetActiveWindow();
        ask.lpstrFilter = filter;
        ask.lpstrFile = path;
        ask.nMaxFile = 2048;
        ask.lpstrDefExt = L"json";
        ask.Flags = OFN_NOCHANGEDIR | OFN_HIDEREADONLY | (save ? OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST : OFN_FILEMUSTEXIST);
        if (save ? GetSaveFileNameW(&ask) : GetOpenFileNameW(&ask)) length = ew_give(path, -1, out, room);
    }
    free(start);
    free(filter);
    free(list);
    return length;
}

/* The keys held down now: 1 Alt, 2 Ctrl, 4 Shift, 8 Windows, plus 256 times the first other key. Also sees the keys
 * that Windows gives to another program. 0 while another program is in front. */
int64_t ew_pressed(void) {
    DWORD process = 0;
    GetWindowThreadProcessId(GetForegroundWindow(), &process);
    if (process != GetCurrentProcessId()) return 0;
    int64_t held = (GetAsyncKeyState(VK_MENU) < 0) | (GetAsyncKeyState(VK_CONTROL) < 0) << 1 | (GetAsyncKeyState(VK_SHIFT) < 0) << 2 | (GetAsyncKeyState(VK_LWIN) < 0 || GetAsyncKeyState(VK_RWIN) < 0) << 3;
    for (int vk = 8; vk < 0xF0; vk++) {
        if ((vk >= VK_SHIFT && vk <= VK_MENU) || (vk >= VK_LSHIFT && vk <= VK_RMENU) || vk == VK_LWIN || vk == VK_RWIN) continue;
        if (GetAsyncKeyState(vk) < 0) return held | (int64_t)vk << 8;
    }
    return held;
}

/* Blood gives its windows no icon, so the taskbar would show an empty one. */
static void dress(HWND window) {
    static HICON icons[2];
    for (int i = 0; i < 2; i++) {
        int size = GetSystemMetrics(i ? SM_CXICON : SM_CXSMICON);
        if (!icons[i]) icons[i] = (HICON)LoadImageW(GetModuleHandleW(NULL), MAKEINTRESOURCEW(1), IMAGE_ICON, size, size, 0);
        if (!icons[i]) icons[i] = ew_icon(size, 1);
        SendMessageW(window, WM_SETICON, i ? ICON_BIG : ICON_SMALL, (LPARAM)icons[i]);
    }
}

/* Our icon, and a light or dark title bar, for this window. 0 when it is not there yet. */
int32_t ew_title_bar(const uint8_t *title, size_t n, int32_t light) {
    wchar_t *w = ew_wide(title, n);
    HWND window = w ? FindWindowW(NULL, w) : NULL;
    BOOL dark = !light;
    free(w);
    if (window) dress(window);
    if (!window || FAILED(DwmSetWindowAttribute(window, 20, &dark, sizeof dark))) return 0;
    /* Windows 10 paints the new colour only when the title bar changes between active and not. */
    BOOL active = GetForegroundWindow() == window;
    SendMessageW(window, WM_NCACTIVATE, !active, 0);
    SendMessageW(window, WM_NCACTIVATE, active, 0);
    return 1;
}

/* While new keys are being chosen, the running app must not act on the old ones. */
int32_t ew_choosing(const uint8_t *name, size_t n, int32_t on) {
    static HANDLE event;
    wchar_t *w = ew_wide(name, n), full[256];
    if (!w) return 0;
    wsprintfW(full, L"Local\\%.200s.Choosing", w);
    free(w);
    if (on > 0) { if (!event) event = CreateEventW(NULL, TRUE, TRUE, full); return event != NULL; }
    if (!on) { if (event) CloseHandle(event); event = NULL; return 0; }
    HANDLE other = OpenEventW(SYNCHRONIZE, FALSE, full);
    if (other) CloseHandle(other);
    return other != NULL;
}

int64_t ew_clipboard(uint8_t *out, size_t room) {
    int64_t length = 0;
    for (int i = 0; i < 10; i++) {
        if (!OpenClipboard(NULL)) { Sleep(20); continue; } /* Another program is looking at it. */
        HANDLE data = GetClipboardData(CF_UNICODETEXT);
        const wchar_t *text = data ? (const wchar_t *)GlobalLock(data) : NULL;
        if (text) {
            length = ew_give(text, -1, out, room);
            GlobalUnlock(data);
        }
        CloseClipboard();
        break;
    }
    return length;
}
