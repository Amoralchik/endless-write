/* What Windows accessibility says about the text box that has the keyboard, and other things about this computer. */
#define COBJMACROS
#include "ew.h"
#include <objbase.h>
#include <oleauto.h>
#include <oleacc.h>
#include <uiautomationclient.h>
#include <shellapi.h>
#include <tlhelp32.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include <wctype.h>

#define LOOK_BACK 64

static const CLSID AUTOMATION = {0xff48dba4, 0x60ef, 0x4201, {0xaa, 0x87, 0x54, 0x10, 0x3e, 0xef, 0x59, 0x4e}};
static const IID AUTOMATION_IID = {0x30cbe57d, 0xd9d0, 0x452a, {0xab, 0x13, 0x7a, 0xc5, 0xac, 0x48, 0x25, 0xee}};
static const IID TEXT_IID = {0x32eba289, 0x3583, 0x42c9, {0x9c, 0x59, 0x3b, 0x6d, 0x9a, 0x1e, 0x9b, 0x6a}};
static const IID VALUE_IID = {0xa94cd8b1, 0x0844, 0x4cd6, {0x9d, 0x2d, 0x64, 0x05, 0x37, 0xab, 0x39, 0xe9}};

static __declspec(thread) IUIAutomation *automation;

IUIAutomation *ew_automation(void) {
    if (automation) return automation;
    CoInitializeEx(NULL, COINIT_MULTITHREADED);
    if (FAILED(CoCreateInstance(&AUTOMATION, NULL, CLSCTX_INPROC_SERVER, &AUTOMATION_IID, (void **)&automation))) automation = NULL;
    return automation;
}

/* ---- Programs ------------------------------------------------------------------------------------- */

static int path_of(DWORD pid, wchar_t *path, DWORD room) {
    HANDLE p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!p) return 0;
    BOOL ok = QueryFullProcessImageNameW(p, 0, path, &room);
    CloseHandle(p);
    return ok;
}

/* The name of the program in front, without ".exe". */
int64_t ew_app(uint8_t *out, size_t room) {
    static SRWLOCK lock = SRWLOCK_INIT;
    static DWORD last;
    static wchar_t name[MAX_PATH];
    DWORD pid = 0;
    GetWindowThreadProcessId(GetForegroundWindow(), &pid);
    AcquireSRWLockExclusive(&lock);
    if (pid != last) {
        wchar_t path[1024];
        name[0] = 0;
        if (path_of(pid, path, 1024)) {
            wchar_t *from = wcsrchr(path, L'\\');
            wcsncpy(name, from ? from + 1 : path, MAX_PATH - 1);
            wchar_t *dot = wcsrchr(name, L'.');
            if (dot) *dot = 0;
        }
        last = pid;
    }
    int64_t n = ew_give(name, -1, out, room);
    ReleaseSRWLockExclusive(&lock);
    return n;
}

/* The programs that are running, one name on each line, without ".exe". */
int64_t ew_programs(uint8_t *out, size_t room) {
    HANDLE all = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (all == INVALID_HANDLE_VALUE) return 0;
    PROCESSENTRY32W p = {sizeof p};
    int64_t used = 0;
    for (BOOL more = Process32FirstW(all, &p); more; more = Process32NextW(all, &p)) {
        wchar_t *dot = wcsrchr(p.szExeFile, L'.');
        if (dot) *dot = 0;
        size_t left = (size_t)used < room ? room - (size_t)used : 0;
        used += ew_give(p.szExeFile, -1, out + (left ? used : 0), left);
        if ((size_t)used < room) out[used] = '\n';
        used++;
    }
    CloseHandle(all);
    return used;
}

/* The games that Windows itself recognised. Entries without a game number can be any program that the Game Bar was
 * once used in, such as Discord. */
static int listed(const wchar_t *path) {
    HKEY list, entry;
    int found = 0;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, L"System\\GameConfigStore\\Children", 0, KEY_READ, &list)) return 0;
    wchar_t name[256], value[1024];
    for (DWORD i = 0; !found; i++) {
        DWORD n = 256;
        if (RegEnumKeyExW(list, i, name, &n, NULL, NULL, NULL, NULL)) break;
        if (RegOpenKeyExW(list, name, 0, KEY_READ, &entry)) continue;
        DWORD size = sizeof value, guid = 0;
        if (!RegGetValueW(entry, NULL, L"MatchedExeFullPath", RRF_RT_REG_SZ, NULL, value, &size) && !_wcsicmp(value, path))
            found = !RegGetValueW(entry, NULL, L"GameDVR_GameGUID", RRF_RT_REG_SZ, NULL, NULL, &guid) && guid > sizeof(wchar_t);
        RegCloseKey(entry);
    }
    RegCloseKey(list);
    return found;
}

/* Whether a full-screen game is in front. Other full-screen windows do not count: people also write in those. */
int32_t ew_game(void) {
    HWND window = GetForegroundWindow();
    RECT area;
    MONITORINFO m = {sizeof m};
    if (!window || !GetWindowRect(window, &area) || !GetMonitorInfoW(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST), &m)) return 0;
    if (area.left > m.rcMonitor.left || area.top > m.rcMonitor.top || area.right < m.rcMonitor.right || area.bottom < m.rcMonitor.bottom) return 0;
    QUERY_USER_NOTIFICATION_STATE state;
    if (SUCCEEDED(SHQueryUserNotificationState(&state)) && state == QUNS_RUNNING_D3D_FULL_SCREEN) return 1;
    /* A maximised window also covers the screen when the taskbar hides itself, but it keeps its title bar. */
    if ((GetWindowLongW(window, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return 0;
    static HWND last_window;
    static DWORD last_pid, last_look;
    static int last_known;
    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    if (window == last_window && pid == last_pid && (last_known || GetTickCount() - last_look < 5000)) return last_known;
    wchar_t path[1024] = L"", low[1024];
    last_known = 0;
    if (path_of(pid, path, 1024)) {
        wcscpy(low, path);
        CharLowerW(low);
        last_known = wcsstr(low, L"\\steamapps\\common\\") != NULL || listed(path);
    }
    last_window = window;
    last_pid = pid;
    last_look = GetTickCount();
    return last_known;
}

/* ---- Text box ---------------------------------------------------------------------------------------- */

enum { EDITABLE, PASSWORD, X, Y, HEIGHT, READABLE, LETTER_AFTER, SELECTED, SELECTED_X, SELECTED_Y, SELECTED_HEIGHT, WINDOW, BOX, COUNT };

/* Without the invisible fillers rich editors put in their text, and only the last line. */
static int64_t give_line(wchar_t *s, uint8_t *out, size_t room) {
    wchar_t *to = s, *line = s;
    for (wchar_t *c = s; *c; c++) {
        wchar_t ch = *c;
        if (ch == 0xFEFF || ch == 0x200B || ch == 0x2060) continue;
        if (ch == 0xA0 || ch == 0xFFFC) ch = L' ';
        *to++ = ch;
        if (ch == L'\r' || ch == L'\n') line = to;
    }
    *to = 0;
    return ew_give(line, (int)(to - line), out, room);
}

static int is_classic(HWND window) {
    wchar_t type[256];
    if (!window || !GetClassNameW(window, type, 256)) return 0;
    CharUpperW(type);
    return !wcscmp(type, L"EDIT") || !wcscmp(type, L"TEDIT") || !wcscmp(type, L"TMEMO") || !wcsncmp(type, L"WINDOWSFORMS10.EDIT.", 20);
}

/* Old-style edit boxes (Notepad, many tools) answer directly, much faster than through accessibility.
 * Returns 0 when this is some other kind of control. */
static int read_classic(HWND window, int64_t *n, uint8_t *out, size_t room, int64_t *length) {
    if (!is_classic(window)) return 0;
    LONG style = GetWindowLongW(window, GWL_STYLE);
    DWORD_PTR result = 0;
    if (style & ES_PASSWORD) { n[PASSWORD] = 1; return 1; }
    /* If it does not answer, assume the worst. */
    if (!SendMessageTimeoutW(window, EM_GETPASSWORDCHAR, 0, 0, SMTO_ABORTIFHUNG, 150, &result) || result) { n[PASSWORD] = 1; return 1; }
    n[EDITABLE] = !(style & ES_READONLY);
    if (!n[EDITABLE] || !SendMessageTimeoutW(window, EM_GETSEL, 0, 0, SMTO_ABORTIFHUNG, 150, &result)) return 1;
    int start = LOWORD(result), end = HIWORD(result);
    n[SELECTED] = start != end;
    if (start != end || start == 0xFFFF) return 1; /* Selected text, or too long for this message. */
    wchar_t *text = (wchar_t *)calloc((size_t)end + 3, sizeof(wchar_t));
    if (text && SendMessageTimeoutW(window, WM_GETTEXT, (WPARAM)end + 2, (LPARAM)text, SMTO_ABORTIFHUNG, 150, &result) && (int)wcslen(text) >= end) {
        n[LETTER_AFTER] = iswalpha(text[end]) != 0;
        text[end] = 0;
        n[READABLE] = 1;
        *length = give_line(text + (end > LOOK_BACK ? end - LOOK_BACK : 0), out, room);
    }
    free(text);
    return 1;
}

/* The last rectangle of a range; `right` for its right edge. */
static int place(IUIAutomationTextRange *range, int right, int64_t *x, int64_t *y, int64_t *height) {
    SAFEARRAY *rects = NULL;
    if (FAILED(IUIAutomationTextRange_GetBoundingRectangles(range, &rects)) || !rects) return 0;
    double *r = NULL;
    LONG low = 0, high = -1;
    int found = 0;
    SafeArrayGetLBound(rects, 1, &low);
    SafeArrayGetUBound(rects, 1, &high);
    if (SUCCEEDED(SafeArrayAccessData(rects, (void **)&r))) {
        for (LONG i = (high - low + 1) / 4 - 1; i >= 0 && !found; i--) {
            double *b = r + i * 4;
            if (!(b[3] > 0) || !isfinite(b[0]) || !isfinite(b[1]) || !isfinite(b[2])) continue;
            *x = (int64_t)round(right ? b[0] + b[2] : b[0]);
            *y = (int64_t)round(b[1]);
            *height = (int64_t)round(b[3]);
            found = 1;
        }
        SafeArrayUnaccessData(rects);
    }
    SafeArrayDestroy(rects);
    return found;
}

static void read_text(IUIAutomationElement *box, IUIAutomationTextPattern *text, int read_only, int64_t *n, uint8_t *out, size_t room, int64_t *length) {
    IUIAutomationTextRangeArray *selection = NULL;
    IUIAutomationTextRange *caret = NULL, *all = NULL, *before = NULL, *after = NULL, *letter = NULL;
    int count = 0, moved = 0, order = 0;
    BSTR raw = NULL, next = NULL;
    if (FAILED(IUIAutomationTextPattern_GetSelection(text, &selection)) || !selection) return;
    IUIAutomationTextRangeArray_get_Length(selection, &count);
    if (count < 1 || FAILED(IUIAutomationTextRangeArray_GetElement(selection, 0, &caret)) || !caret) goto done;
    if (!n[EDITABLE] && !read_only) {
        /* Rich editors without a proper role still say whether their text can be changed. */
        VARIANT locked;
        VariantInit(&locked);
        if (SUCCEEDED(IUIAutomationTextRange_GetAttributeValue(caret, UIA_IsReadOnlyAttributeId, &locked))) n[EDITABLE] = locked.vt == VT_BOOL && !locked.boolVal;
        VariantClear(&locked);
    }
    if (!n[EDITABLE]) goto done;
    IUIAutomationTextRange_CompareEndpoints(caret, TextPatternRangeEndpoint_Start, caret, TextPatternRangeEndpoint_End, &order);
    if (order) {
        n[SELECTED] = 1;
        place(caret, 1, &n[SELECTED_X], &n[SELECTED_Y], &n[SELECTED_HEIGHT]);
        goto done;
    }
    /* Ranges can run past the box into the page around it: always stay inside. */
    if (FAILED(IUIAutomationTextPattern_get_DocumentRange(text, &all)) || !all || FAILED(IUIAutomationTextRange_Clone(caret, &before)) || !before) goto done;
    IUIAutomationTextRange_MoveEndpointByUnit(before, TextPatternRangeEndpoint_Start, TextUnit_Character, -LOOK_BACK, &moved);
    IUIAutomationTextRange_CompareEndpoints(before, TextPatternRangeEndpoint_Start, all, TextPatternRangeEndpoint_Start, &order);
    if (order < 0) IUIAutomationTextRange_MoveEndpointByRange(before, TextPatternRangeEndpoint_Start, all, TextPatternRangeEndpoint_Start);
    if (SUCCEEDED(IUIAutomationTextRange_GetText(before, LOOK_BACK * 2, &raw))) {
        n[READABLE] = 1;
        *length = raw ? give_line(raw, out, room) : 0;
    }
    if (SUCCEEDED(IUIAutomationTextRange_Clone(caret, &after)) && after) {
        IUIAutomationTextRange_MoveEndpointByUnit(after, TextPatternRangeEndpoint_End, TextUnit_Character, 1, &moved);
        IUIAutomationTextRange_CompareEndpoints(after, TextPatternRangeEndpoint_End, all, TextPatternRangeEndpoint_End, &order);
        if (order <= 0 && SUCCEEDED(IUIAutomationTextRange_GetText(after, 1, &next)) && next) n[LETTER_AFTER] = iswalpha(next[0]) != 0;
    }
    if (!place(caret, 0, &n[X], &n[Y], &n[HEIGHT]) && *length > 0 && SUCCEEDED(IUIAutomationTextRange_Clone(caret, &letter)) && letter) {
        /* Browsers give no rectangle for a bare caret; the right edge of the last letter is the same place. */
        IUIAutomationTextRange_MoveEndpointByUnit(letter, TextPatternRangeEndpoint_Start, TextUnit_Character, -1, &moved);
        place(letter, 1, &n[X], &n[Y], &n[HEIGHT]);
    }
    if (!n[HEIGHT]) {
        RECT r;
        if (SUCCEEDED(IUIAutomationElement_get_CurrentBoundingRectangle(box, &r)) && r.bottom > r.top && r.bottom - r.top < 200) {
            n[X] = r.left + 8;
            n[Y] = r.top;
            n[HEIGHT] = r.bottom - r.top;
        }
    }
done:
    SysFreeString(raw);
    SysFreeString(next);
    if (letter) IUIAutomationTextRange_Release(letter);
    if (after) IUIAutomationTextRange_Release(after);
    if (before) IUIAutomationTextRange_Release(before);
    if (all) IUIAutomationTextRange_Release(all);
    if (caret) IUIAutomationTextRange_Release(caret);
    IUIAutomationTextRangeArray_Release(selection);
}

static void read_accessible(int64_t *n, uint8_t *out, size_t room, int64_t *length) {
    IUIAutomation *a = ew_automation();
    IUIAutomationElement *box = NULL;
    if (!a || FAILED(IUIAutomation_GetFocusedElement(a, &box)) || !box) return;
    BOOL secret = FALSE, read_only = FALSE;
    CONTROLTYPEID type = 0;
    IUIAutomationValuePattern *value = NULL;
    IUIAutomationTextPattern *text = NULL;
    SAFEARRAY *id = NULL;
    IUIAutomationElement_get_CurrentIsPassword(box, &secret);
    if (secret) { n[PASSWORD] = 1; goto done; }
    if (SUCCEEDED(IUIAutomationElement_GetRuntimeId(box, &id)) && id) {
        LONG low = 0, high = -1, part;
        uint64_t hash = 1469598103934665603ull;
        SafeArrayGetLBound(id, 1, &low);
        SafeArrayGetUBound(id, 1, &high);
        for (LONG i = low; i <= high; i++) if (SUCCEEDED(SafeArrayGetElement(id, &i, &part))) hash = (hash ^ (uint32_t)part) * 1099511628211ull;
        n[BOX] = (int64_t)(hash >> 1);
        SafeArrayDestroy(id);
    }
    IUIAutomationElement_get_CurrentControlType(box, &type);
    if (SUCCEEDED(IUIAutomationElement_GetCurrentPatternAs(box, UIA_ValuePatternId, &VALUE_IID, (void **)&value)) && value) {
        IUIAutomationValuePattern_get_CurrentIsReadOnly(value, &read_only);
        IUIAutomationValuePattern_Release(value);
    }
    if (type == UIA_EditControlTypeId && !read_only) n[EDITABLE] = 1;
    if (SUCCEEDED(IUIAutomationElement_GetCurrentPatternAs(box, UIA_TextPatternId, &TEXT_IID, (void **)&text)) && text) {
        read_text(box, text, read_only, n, out, room, length);
        IUIAutomationTextPattern_Release(text);
    }
done:
    IUIAutomationElement_Release(box);
}

/* Slow apps can take a while to answer, so never call this from the thread that answers for the keys.
 * Returns the length of the text before the caret on its line, up to 64 characters. */
int64_t ew_inspect(int64_t *n, size_t count, uint8_t *out, size_t room) {
    int64_t length = 0;
    if (count < COUNT) return 0;
    memset(n, 0, count * sizeof *n);
    GUITHREADINFO gui = {sizeof gui};
    GetGUIThreadInfo(0, &gui);
    n[WINDOW] = (int64_t)(intptr_t)gui.hwndFocus;
    POINT corner = {gui.rcCaret.left, gui.rcCaret.top};
    int64_t height = gui.hwndCaret ? gui.rcCaret.bottom - gui.rcCaret.top : 0;
    if (height > 0) { ClientToScreen(gui.hwndCaret, &corner); n[EDITABLE] = 1; }
    if (!read_classic(gui.hwndFocus, n, out, room, &length)) read_accessible(n, out, room, &length);
    if (!n[HEIGHT] && height > 0) { n[X] = corner.x; n[Y] = corner.y; n[HEIGHT] = height; }
    return length;
}

/* ---- After the caret --------------------------------------------------------------------------------------- */

#define SAMPLE 12

/* Copies text without what rich editors hide in it. Returns its length. */
static int visible(const wchar_t *from, wchar_t *to, int room) {
    int n = 0;
    for (; from && *from && n < room - 1; from++) if (*from != 0xFEFF && *from != 0x200B && *from != 0x2060) to[n++] = *from == 0xA0 ? L' ' : *from;
    to[n] = 0;
    return n;
}

/* The same as below for an old-style edit box. It does not tell its font. */
static int64_t after_classic(const GUITHREADINFO *gui, int64_t *n, uint8_t *out, size_t room) {
    HWND box = gui->hwndFocus;
    DWORD_PTR result = 0;
    int high = gui->rcCaret.bottom - gui->rcCaret.top;
    if (gui->hwndCaret != box || high < 6 || !SendMessageTimeoutW(box, EM_GETSEL, 0, 0, SMTO_ABORTIFHUNG, 150, &result)) return -20;
    int end = HIWORD(result), from = end;
    if (LOWORD(result) != end || !end || end == 0xFFFF) return -21;
    wchar_t *text = (wchar_t *)calloc((size_t)end + 3, sizeof(wchar_t)), given[SAMPLE + 4] = L"";
    if (!text || !SendMessageTimeoutW(box, WM_GETTEXT, (WPARAM)end + 2, (LPARAM)text, SMTO_ABORTIFHUNG, 150, &result) || (int)wcslen(text) < end) { free(text); return -22; }
    wchar_t next = text[end];
    text[end] = 0;
    while (from > 0 && end - from < SAMPLE && text[from - 1] != L'\r' && text[from - 1] != L'\n') from--;
    wcscpy(given, text + from);
    free(text);
    if ((next && next != L'\r' && next != L'\n') || from == end) return -23;
    RECT area, caret = gui->rcCaret;
    GetClientRect(box, &area);
    if (caret.left < 0 || caret.top < 0 || caret.bottom > area.bottom + high / 3) return -24; /* Scrolled away. */
    if (SendMessageTimeoutW(box, EM_POSFROMCHAR, (WPARAM)from, 0, SMTO_ABORTIFHUNG, 150, &result) && (DWORD)result != 0xFFFFFFFF && abs((short)HIWORD(result) - caret.top) < high / 2)
        n[4] = caret.left - (short)LOWORD(result);
    MapWindowPoints(box, NULL, (POINT *)&area, 2);
    MapWindowPoints(box, NULL, (POINT *)&caret, 2);
    n[0] = caret.left;
    n[1] = caret.top;
    n[2] = high;
    n[3] = area.right;
    wcscat(given, L"\n");
    return ew_give(given, -1, out, room);
}

/* Where text after the caret would go. n: x, top and height of the caret, the right edge of the text box, and how wide the
 * app draws the sample, or 0. out: the sample, which is some text before the caret, and the name of its font, one on each
 * line. Less than 1 when something follows on the line, or when the app does not say exactly where the caret is. */
int64_t ew_after_caret(int64_t *n, size_t count, uint8_t *out, size_t room) {
    IUIAutomation *a = ew_automation();
    IUIAutomationElement *box = NULL;
    IUIAutomationTextPattern *text = NULL;
    IUIAutomationTextRangeArray *selection = NULL;
    IUIAutomationTextRange *caret = NULL, *all = NULL, *after = NULL, *before = NULL;
    SAFEARRAY *rects = NULL;
    BSTR raw = NULL, next = NULL;
    wchar_t seen[SAMPLE * 2 + 4], given[SAMPLE + LF_FACESIZE + 8] = L"";
    int64_t result = 0; /* Less than 0 for each reason to give up. */
    int many = 0, order = 0, moved = 0, back = SAMPLE;
    RECT area, frame;
    if (count < 5) return 0;
    memset(n, 0, count * sizeof *n);
    GUITHREADINFO gui = {sizeof gui};
    GetGUIThreadInfo(0, &gui);
    if (is_classic(gui.hwndFocus)) return after_classic(&gui, n, out, room);
    if (!a || FAILED(IUIAutomation_GetFocusedElement(a, &box)) || !box) return 0;
    if (FAILED(IUIAutomationElement_GetCurrentPatternAs(box, UIA_TextPatternId, &TEXT_IID, (void **)&text)) || !text) { result = -1; goto done; }
    if (FAILED(IUIAutomationTextPattern_GetSelection(text, &selection)) || !selection) { result = -2; goto done; }
    IUIAutomationTextRangeArray_get_Length(selection, &many);
    if (many != 1 || FAILED(IUIAutomationTextRangeArray_GetElement(selection, 0, &caret)) || !caret) { result = -3; goto done; }
    IUIAutomationTextRange_CompareEndpoints(caret, TextPatternRangeEndpoint_Start, caret, TextPatternRangeEndpoint_End, &order);
    if (order || FAILED(IUIAutomationTextPattern_get_DocumentRange(text, &all)) || !all) { result = -4; goto done; }

    /* Nothing but the end of the line may follow. */
    if (FAILED(IUIAutomationTextRange_Clone(caret, &after)) || !after) { result = -5; goto done; }
    IUIAutomationTextRange_MoveEndpointByUnit(after, TextPatternRangeEndpoint_End, TextUnit_Character, 2, &moved);
    IUIAutomationTextRange_CompareEndpoints(after, TextPatternRangeEndpoint_End, all, TextPatternRangeEndpoint_End, &order);
    if (order > 0) IUIAutomationTextRange_MoveEndpointByRange(after, TextPatternRangeEndpoint_End, all, TextPatternRangeEndpoint_End);
    if (FAILED(IUIAutomationTextRange_GetText(after, 4, &next))) { result = -6; goto done; }
    if (visible(next, seen, 8) && seen[0] != L'\r' && seen[0] != L'\n') { result = -7; goto done; }

    /* The last letters of the line, twice: first to see where the line starts. */
    for (int turn = 0; turn < 2; turn++) {
        if (before) IUIAutomationTextRange_Release(before);
        SysFreeString(raw);
        before = NULL;
        raw = NULL;
        if (FAILED(IUIAutomationTextRange_Clone(caret, &before)) || !before) { result = -8; goto done; }
        IUIAutomationTextRange_MoveEndpointByUnit(before, TextPatternRangeEndpoint_Start, TextUnit_Character, -back, &moved);
        IUIAutomationTextRange_CompareEndpoints(before, TextPatternRangeEndpoint_Start, all, TextPatternRangeEndpoint_Start, &order);
        if (order < 0) IUIAutomationTextRange_MoveEndpointByRange(before, TextPatternRangeEndpoint_Start, all, TextPatternRangeEndpoint_Start);
        if (FAILED(IUIAutomationTextRange_GetText(before, SAMPLE * 2, &raw)) || !raw) { result = -9; goto done; }
        wchar_t *line = NULL;
        for (wchar_t *c = raw; *c; c++) if (*c == L'\r' || *c == L'\n') line = c + 1;
        if (!line) break;
        back = (int)wcslen(line);
        if (!back || turn) { result = -10; goto done; }
    }
    if (!visible(raw, seen, SAMPLE * 2 + 1)) { result = -11; goto done; }
    if (FAILED(IUIAutomationTextRange_GetBoundingRectangles(before, &rects)) || !rects) { result = -12; goto done; }
    double *r = NULL;
    LONG low = 0, high = -1;
    SafeArrayGetLBound(rects, 1, &low);
    SafeArrayGetUBound(rects, 1, &high);
    LONG found = (high - low + 1) / 4;
    if (found > 0 && SUCCEEDED(SafeArrayAccessData(rects, (void **)&r))) {
        double *b = r + (found - 1) * 4;
        if (b[2] > 0 && b[3] > 0 && b[3] < 400 && isfinite(b[0]) && isfinite(b[1]) && isfinite(b[2])) {
            n[0] = (int64_t)round(b[0] + b[2]);
            n[1] = (int64_t)round(b[1]);
            n[2] = (int64_t)round(b[3]);
            n[4] = found == 1 ? (int64_t)round(b[2]) : 0;
        }
        SafeArrayUnaccessData(rects);
    }
    if (n[2] <= 0) { result = -13; goto done; }
    /* An old-style caret says it best: some apps leave a last space out of the rectangle. */
    if (gui.hwndCaret && gui.rcCaret.bottom - gui.rcCaret.top > 5) {
        POINT corner = {gui.rcCaret.left, gui.rcCaret.top};
        ClientToScreen(gui.hwndCaret, &corner);
        if (corner.y < n[1] + n[2] && corner.y + gui.rcCaret.bottom - gui.rcCaret.top > n[1] && llabs(corner.x - n[0]) < n[2]) {
            if (n[4]) n[4] += corner.x - n[0];
            n[0] = corner.x;
        }
    }
    if (FAILED(IUIAutomationElement_get_CurrentBoundingRectangle(box, &area)) || !GetWindowRect(GetForegroundWindow(), &frame) || !IntersectRect(&area, &area, &frame)) { result = -14; goto done; }
    if (n[0] < area.left || n[0] >= area.right || n[1] + n[2] / 2 < area.top || n[1] + n[2] / 2 > area.bottom) { result = -15; goto done; } /* Scrolled away. */
    n[3] = area.right;
    wcscpy(given, seen);
    wcscat(given, L"\n");
    VARIANT font;
    VariantInit(&font);
    if (SUCCEEDED(IUIAutomationTextRange_GetAttributeValue(before, UIA_FontNameAttributeId, &font)) && font.vt == VT_BSTR && font.bstrVal && wcslen(font.bstrVal) < LF_FACESIZE) wcscat(given, font.bstrVal);
    VariantClear(&font);
    result = ew_give(given, -1, out, room);
done:
    if (rects) SafeArrayDestroy(rects);
    SysFreeString(raw);
    SysFreeString(next);
    if (before) IUIAutomationTextRange_Release(before);
    if (after) IUIAutomationTextRange_Release(after);
    if (all) IUIAutomationTextRange_Release(all);
    if (caret) IUIAutomationTextRange_Release(caret);
    if (selection) IUIAutomationTextRangeArray_Release(selection);
    if (text) IUIAutomationTextPattern_Release(text);
    IUIAutomationElement_Release(box);
    return result;
}

/* ---- Screen readers -------------------------------------------------------------------------------------- */

/* Windows reads a text out when it changes only on a window that has this mark. */
void ew_live_region(HWND label) {
    static const CLSID SERVICES = {0xb5f8350b, 0x0548, 0x48b1, {0xa6, 0xee, 0x88, 0xbd, 0x00, 0xb4, 0xa5, 0xe7}};
    static const IID SERVICES_IID = {0x6e26e776, 0x04f0, 0x495d, {0x80, 0xe4, 0x33, 0x30, 0x35, 0x2e, 0x31, 0x69}};
    static const GUID LIVE = {0xc12bcd8e, 0x2a8e, 0x4950, {0x8a, 0xe7, 0x36, 0x25, 0x11, 0x1d, 0x58, 0xeb}};
    CoInitializeEx(NULL, COINIT_APARTMENTTHREADED);
    IAccPropServices *services = NULL;
    if (FAILED(CoCreateInstance(&SERVICES, NULL, CLSCTX_INPROC_SERVER, &SERVICES_IID, (void **)&services))) return;
    VARIANT polite;
    VariantInit(&polite);
    polite.vt = VT_I4;
    polite.lVal = 1;
    IAccPropServices_SetHwndProp(services, label, (DWORD)OBJID_CLIENT, CHILDID_SELF, LIVE, polite);
    IAccPropServices_Release(services);
}

/* ---- Windows settings ------------------------------------------------------------------------------------- */

/* A number from the user's part of the registry. */
int64_t ew_registry(const uint8_t *key, size_t n, const uint8_t *name, size_t m, int64_t otherwise) {
    wchar_t *k = ew_wide(key, n), *v = ew_wide(name, m);
    DWORD value = 0, size = sizeof value;
    LSTATUS s = k && v ? RegGetValueW(HKEY_CURRENT_USER, k, v, RRF_RT_REG_DWORD, NULL, &value, &size) : ERROR_OUTOFMEMORY;
    free(k);
    free(v);
    return s ? otherwise : (int64_t)value;
}

/* The colours of a contrast theme: background, text, highlight and the text on it. 0 when none is on. */
int32_t ew_contrast(uint32_t *out, size_t count) {
    HIGHCONTRASTW info = {sizeof info};
    if (count < 4 || !SystemParametersInfoW(SPI_GETHIGHCONTRAST, sizeof info, &info, 0) || !(info.dwFlags & HCF_HIGHCONTRASTON)) return 0;
    static const int index[] = {COLOR_WINDOW, COLOR_WINDOWTEXT, COLOR_HIGHLIGHT, COLOR_HIGHLIGHTTEXT};
    for (int i = 0; i < 4; i++) {
        DWORD c = GetSysColor(index[i]);
        out[i] = 0xFF000000u | GetRValue(c) << 16 | GetGValue(c) << 8 | GetBValue(c);
    }
    return 1;
}

int32_t ew_open(const uint8_t *what, size_t n) {
    wchar_t *w = ew_wide(what, n);
    int32_t ok = w && (INT_PTR)ShellExecuteW(NULL, L"open", w, NULL, NULL, SW_SHOWNORMAL) > 32;
    free(w);
    return ok;
}

#define RUN L"Software\\Microsoft\\Windows\\CurrentVersion\\Run"

int32_t ew_starts_with_windows(const uint8_t *name, size_t n) {
    wchar_t *w = ew_wide(name, n);
    int32_t yes = w && !RegGetValueW(HKEY_CURRENT_USER, RUN, w, RRF_RT_REG_SZ, NULL, NULL, NULL);
    free(w);
    return yes;
}

int32_t ew_start_with_windows(const uint8_t *name, size_t n, int32_t on) {
    wchar_t *w = ew_wide(name, n), path[MAX_PATH], line[MAX_PATH + 4];
    LSTATUS s = ERROR_OUTOFMEMORY;
    if (w && on && GetModuleFileNameW(NULL, path, MAX_PATH)) {
        wsprintfW(line, L"\"%s\"", path);
        s = RegSetKeyValueW(HKEY_CURRENT_USER, RUN, w, REG_SZ, line, (DWORD)((wcslen(line) + 1) * sizeof(wchar_t)));
    } else if (w && !on) s = RegDeleteKeyValueW(HKEY_CURRENT_USER, RUN, w);
    free(w);
    return s == ERROR_SUCCESS;
}

/* ---- Files ------------------------------------------------------------------------------------------------- */

/* Adds a line with the time to the log, which starts anew when it is full. Never pass typed text here. */
void ew_log(const uint8_t *path, size_t n, const uint8_t *line, size_t m) {
    static SRWLOCK lock = SRWLOCK_INIT;
    wchar_t *w = ew_wide(path, n);
    char time[32];
    SYSTEMTIME t;
    WIN32_FILE_ATTRIBUTE_DATA info;
    DWORD done;
    if (!w) return;
    GetLocalTime(&t);
    int size = wsprintfA(time, "%04d-%02d-%02d %02d:%02d:%02d ", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
    AcquireSRWLockExclusive(&lock);
    if (GetFileAttributesExW(w, GetFileExInfoStandard, &info) && info.nFileSizeLow > 256 * 1024) DeleteFileW(w);
    HANDLE f = CreateFileW(w, FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, NULL, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f != INVALID_HANDLE_VALUE) {
        WriteFile(f, time, (DWORD)size, &done, NULL);
        WriteFile(f, line, (DWORD)m, &done, NULL);
        WriteFile(f, "\r\n", 2, &done, NULL);
        CloseHandle(f);
    }
    ReleaseSRWLockExclusive(&lock);
    free(w);
}

/* The program itself. */
int64_t ew_program(uint8_t *out, size_t room) {
    wchar_t path[1024];
    return GetModuleFileNameW(NULL, path, 1024) ? ew_give(path, -1, out, room) : 0;
}

/* Starts this program once more, for another window. */
int32_t ew_again(const uint8_t *arguments, size_t n) {
    wchar_t *a = ew_wide(arguments, n), path[1024], *line = a ? (wchar_t *)calloc(wcslen(a) + 1032, sizeof(wchar_t)) : NULL;
    STARTUPINFOW si = {sizeof si};
    PROCESS_INFORMATION pi;
    BOOL ok = FALSE;
    if (line && GetModuleFileNameW(NULL, path, 1024)) {
        wcscpy(line, L"\"");
        wcscat(line, path);
        wcscat(line, L"\" ");
        wcscat(line, a);
        ok = CreateProcessW(path, line, NULL, NULL, FALSE, 0, NULL, NULL, &si, &pi);
        if (ok) {
            AllowSetForegroundWindow(pi.dwProcessId);
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }
    }
    free(line);
    free(a);
    return ok;
}

/* Brings the window with this title to the front. 0 when there is none. */
int32_t ew_front(const uint8_t *title, size_t n) {
    wchar_t *w = ew_wide(title, n);
    HWND window = w ? FindWindowW(NULL, w) : NULL;
    free(w);
    if (!window) return 0;
    if (IsIconic(window)) ShowWindow(window, SW_RESTORE);
    return SetForegroundWindow(window);
}

void ew_message(const uint8_t *text, size_t n) {
    wchar_t *w = ew_wide(text, n);
    if (w) MessageBoxW(NULL, w, L"Endless Write", MB_OK | MB_ICONERROR | MB_SETFOREGROUND);
    free(w);
}
