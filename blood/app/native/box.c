/* A text box of Windows inside our own window, because Blood's cannot have more than one line or hide a key yet. It lives in
 * a borderless window that belongs to ours and follows it: ours is drawn in a way that would cover a child window. */
#include "ew.h"
#include <richedit.h>
#include <stdlib.h>
#include <string.h>

#pragma comment(lib, "uxtheme.lib")
HRESULT WINAPI SetWindowTheme(HWND window, LPCWSTR name, LPCWSTR list);

static HWND owner, frame, box;
static WNDPROC owner_proc, box_proc;
static HFONT font;
static double place[4];       /* In points, inside our window. */
static COLORREF back, ink;
static int font_dpi, wanted;
static int secret;            /* One line for a key: shows dots, and Enter means that it is complete. */
static double edge[2];        /* Top and bottom of what scrolls around it, or both 0. */
static wchar_t hint[300];     /* Shown while it is empty. */
static HBRUSH paper;
static int empty_before = 1;
#define COMPLETE VK_F9        /* What our window gets for Enter in a key. */

static void hide(void) {
    if (!IsWindowVisible(frame)) return;
    if (GetForegroundWindow() == frame) SetForegroundWindow(owner);
    ShowWindow(frame, SW_HIDE);
}

static void follow(void) {
    if (!frame) return;
    if (!wanted || !IsWindowVisible(owner) || IsIconic(owner)) { hide(); return; }
    double scale = GetDpiForWindow(owner) / 96.0;
    POINT at = {(LONG)(place[0] * scale + 0.5), (LONG)(place[1] * scale + 0.5)};
    int width = (int)(place[2] * scale + 0.5), height = (int)(place[3] * scale + 0.5);
    int full = height, above = 0;
    if (edge[1] > edge[0]) {
        /* Only the part that is not scrolled away. */
        int top = (int)(edge[0] * scale + 0.5), bottom = (int)(edge[1] * scale + 0.5);
        if (at.y < top) { above = top - at.y; at.y = top; height -= above; }
        if (at.y + height > bottom) height = bottom - at.y;
        if (height < 4) { hide(); return; }
    }
    ClientToScreen(owner, &at);
    if (font_dpi != (int)GetDpiForWindow(owner)) {
        HFONT old = font;
        font_dpi = (int)GetDpiForWindow(owner);
        font = CreateFontW(-MulDiv(14, font_dpi, 96), 0, 0, 0, FW_NORMAL, 0, 0, 0, DEFAULT_CHARSET, 0, 0, CLEARTYPE_QUALITY, 0, L"Segoe UI");
        SendMessageW(box, WM_SETFONT, (WPARAM)font, TRUE);
        if (old) DeleteObject(old);
        if (!secret) {
            SendMessageW(box, EM_SETBKGNDCOLOR, 0, back);
            CHARFORMAT2W look = {0};
            look.cbSize = sizeof look;
            look.dwMask = CFM_COLOR;
            look.crTextColor = ink;
            SendMessageW(box, EM_SETCHARFORMAT, SCF_ALL, (LPARAM)&look);
            SendMessageW(box, EM_SETCHARFORMAT, SCF_DEFAULT, (LPARAM)&look);
        }
    }
    SetWindowPos(frame, NULL, at.x, at.y, width, height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    if (secret) { int line = MulDiv(20, font_dpi, 96); MoveWindow(box, 0, (full - line) / 2 - above, width, line, TRUE); }
    else MoveWindow(box, 0, -above, width, full, TRUE);
}

static LRESULT CALLBACK on_owner(HWND h, UINT m, WPARAM w, LPARAM l) {
    LRESULT r = CallWindowProcW(owner_proc, h, m, w, l);
    if (m == WM_WINDOWPOSCHANGED || m == WM_MOVE || m == WM_SHOWWINDOW) follow();
    return r;
}

static LRESULT CALLBACK on_frame(HWND h, UINT m, WPARAM w, LPARAM l) {
    if (m == WM_ACTIVATE) {
        /* Both are one window to the user, so the title bar stays bright while the text has the keyboard. */
        if (LOWORD(w)) { SendMessageW(owner, WM_NCACTIVATE, TRUE, 0); SetFocus(box); }
        else if ((HWND)l != owner) SendMessageW(owner, WM_NCACTIVATE, FALSE, 0);
        return 0;
    }
    if (m == WM_SETFOCUS) { SetFocus(box); return 0; }
    if (m == WM_CTLCOLOREDIT) { SetTextColor((HDC)w, ink); SetBkColor((HDC)w, back); return (LRESULT)paper; }
    if (m == WM_ERASEBKGND && paper) { RECT r; GetClientRect(h, &r); FillRect((HDC)w, &r, paper); return 1; }
    if (m == WM_CLOSE) { PostMessageW(owner, WM_CLOSE, 0, 0); return 0; }
    return DefWindowProcW(h, m, w, l);
}

static void draw_hint(void) {
    HDC dc = GetDC(box);
    RECT r;
    GetClientRect(box, &r);
    HGDIOBJ old = SelectObject(dc, font);
    SetBkMode(dc, TRANSPARENT);
    SetTextColor(dc, RGB((GetRValue(ink) * 6 + GetRValue(back) * 4) / 10, (GetGValue(ink) * 6 + GetGValue(back) * 4) / 10, (GetBValue(ink) * 6 + GetBValue(back) * 4) / 10));
    r.left += 1;
    DrawTextW(dc, hint, -1, &r, DT_NOPREFIX | (secret ? DT_SINGLELINE | DT_VCENTER : DT_WORDBREAK));
    SelectObject(dc, old);
    ReleaseDC(box, dc);
}

static LRESULT handle(HWND h, UINT m, WPARAM w, LPARAM l) {
    LRESULT r = CallWindowProcW(box_proc, h, m, w, l);
    if (m == WM_PAINT) { if (hint[0] && !GetWindowTextLengthW(h)) draw_hint(); }
    else if (hint[0] && (m == WM_CHAR || m == WM_KEYDOWN || m == WM_PASTE || m == WM_CUT || m == WM_CLEAR || m == WM_UNDO || m == WM_SETTEXT || m == WM_COMMAND || m == EM_REPLACESEL)) {
        int empty = !GetWindowTextLengthW(h);
        if (empty != empty_before) { empty_before = empty; InvalidateRect(h, NULL, TRUE); }
    }
    return r;
}

static LRESULT CALLBACK on_box(HWND h, UINT m, WPARAM w, LPARAM l) {
    int ctrl = GetKeyState(VK_CONTROL) < 0;
    /* These belong to the window around it: cancel, replace, and on to the buttons. */
    if (m == WM_KEYDOWN && (w == VK_ESCAPE || w == VK_TAB || (w == VK_RETURN && ctrl))) {
        SetForegroundWindow(owner);
        SetFocus(owner);
        PostMessageW(owner, WM_KEYDOWN, w, l);
        PostMessageW(owner, WM_KEYUP, w, l | 0xC0000000);
        return 0;
    }
    if (secret && w == VK_RETURN && (m == WM_KEYDOWN || m == WM_CHAR)) {
        if (m == WM_KEYDOWN) { PostMessageW(owner, WM_KEYDOWN, COMPLETE, 1); PostMessageW(owner, WM_KEYUP, COMPLETE, 0xC0000001); }
        return 0;
    }
    /* Undo takes back a word at a time, not everything that was typed. */
    if (!secret && m == WM_CHAR && (w == ' ' || w == 13)) SendMessageW(h, EM_STOPGROUPTYPING, 0, 0);
    if (m == WM_CHAR && (w == 27 || w == 9 || w == 10)) return 0;
    if (m == WM_GETDLGCODE) return DLGC_WANTALLKEYS | DLGC_WANTCHARS | DLGC_WANTARROWS;
    return handle(h, m, w, l);
}

static int make(const uint8_t *title, size_t n) {
    if (box) return 1;
    DWORD process = 0;
    wchar_t *w = ew_wide(title, n);
    owner = w ? FindWindowW(NULL, w) : NULL;
    free(w);
    if (owner) GetWindowThreadProcessId(owner, &process);
    if (!owner || process != GetCurrentProcessId() || !LoadLibraryExW(L"Msftedit.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32)) return 0;
    WNDCLASSW kind = {0};
    kind.lpfnWndProc = on_frame;
    kind.hInstance = GetModuleHandleW(NULL);
    kind.hCursor = LoadCursorW(NULL, (LPCWSTR)IDC_IBEAM);
    kind.lpszClassName = L"EndlessWriteText";
    RegisterClassW(&kind);
    frame = CreateWindowExW(WS_EX_TOOLWINDOW, kind.lpszClassName, L"Text", WS_POPUP | WS_CLIPCHILDREN, 0, 0, 10, 10, owner, NULL, kind.hInstance, NULL);
    if (!frame) return 0;
    if (secret) box = CreateWindowExW(0, L"EDIT", L"", WS_CHILD | WS_VISIBLE | ES_PASSWORD | ES_AUTOHSCROLL, 0, 0, 10, 10, frame, NULL, kind.hInstance, NULL);
    else box = CreateWindowExW(0, L"RICHEDIT50W", L"", WS_CHILD | WS_VISIBLE | WS_VSCROLL | ES_MULTILINE | ES_AUTOVSCROLL | ES_WANTRETURN | ES_NOOLEDRAGDROP,
                          0, 0, 10, 10, frame, NULL, kind.hInstance, NULL);
    if (!box) { DestroyWindow(frame); frame = NULL; return 0; }
    if (secret) { SendMessageW(box, EM_SETPASSWORDCHAR, 0x2022, 0); SendMessageW(box, EM_LIMITTEXT, 1000, 0); }
    else {
        SendMessageW(box, EM_SETTEXTMODE, TM_PLAINTEXT | TM_MULTILEVELUNDO, 0);
        SendMessageW(box, EM_EXLIMITTEXT, 0, 1000000);
    }
    box_proc = (WNDPROC)SetWindowLongPtrW(box, GWLP_WNDPROC, (LONG_PTR)on_box);
    if (!owner_proc) owner_proc = (WNDPROC)SetWindowLongPtrW(owner, GWLP_WNDPROC, (LONG_PTR)on_owner);
    return 1;
}

/* What the box is for: several lines of text, or a key that nobody should read along. Empties it. */
void ew_box_kind(int32_t key, const uint8_t *text, size_t n) {
    wchar_t *w = ew_wide(text, n);
    if (w) { wcsncpy(hint, w, 299); free(w); }
    if (box && secret != (key != 0)) {
        wanted = 0;
        hide();
        DestroyWindow(frame);
        frame = box = NULL;
        font_dpi = 0;
    }
    secret = key != 0;
    empty_before = 1;
    if (box) { SetWindowTextW(box, L""); InvalidateRect(box, NULL, TRUE); }
}

/* n: x, y, width and height in hundredths of a point, the colours of the paper and the ink, and whether it is dark.
 * Then may follow the top
 * and bottom of what it scrolls in. With less than seven, the box hides. */
void ew_box_place(const uint8_t *title, size_t length, const int64_t *n, size_t count) {
    if (count < 7) { if (wanted) { wanted = 0; follow(); } return; }
    if (!make(title, length)) return;
    double now[4], around[2] = {count > 8 ? (double)n[7] / 100.0 : 0, count > 8 ? (double)n[8] / 100.0 : 0};
    COLORREF b = RGB((n[4] >> 16) & 255, (n[4] >> 8) & 255, n[4] & 255), colour = RGB((n[5] >> 16) & 255, (n[5] >> 8) & 255, n[5] & 255);
    int fresh = !wanted || !paper || b != back || colour != ink;
    int same = !fresh && around[0] == edge[0] && around[1] == edge[1] && font_dpi == (int)GetDpiForWindow(owner);
    for (int i = 0; i < 4; i++) { now[i] = (double)n[i] / 100.0; if (now[i] != place[i]) same = 0; }
    if (same) return;
    for (int i = 0; i < 4; i++) place[i] = now[i];
    edge[0] = around[0];
    edge[1] = around[1];
    if (fresh) {
        back = b;
        ink = colour;
        if (paper) DeleteObject(paper);
        paper = CreateSolidBrush(back);
        SetWindowTheme(box, n[6] ? L"DarkMode_Explorer" : L"Explorer", NULL);
        font_dpi = 0;
    }
    wanted = 1;
    follow();
}

/* Shows a text. `edit`: the user may change it. While it is still being written, the end stays in view. */
void ew_box_put(const uint8_t *title, size_t length, const uint8_t *text, size_t n, int32_t edit) {
    if (!make(title, length)) return;
    wchar_t *w = ew_wide(text, n);
    if (!w) return;
    SendMessageW(box, WM_SETREDRAW, FALSE, 0);
    if (secret) { SetWindowTextW(box, w); SendMessageW(box, WM_SETREDRAW, TRUE, 0); InvalidateRect(box, NULL, TRUE); free(w); return; }
    SendMessageW(box, EM_SETREADONLY, FALSE, 0);
    SetWindowTextW(box, w);
    SendMessageW(box, EM_SETREADONLY, !edit, 0);
    if (edit) SendMessageW(box, EM_SETSEL, 0, 0);
    SendMessageW(box, WM_SETREDRAW, TRUE, 0);
    if (edit) SendMessageW(box, WM_VSCROLL, SB_TOP, 0); else SendMessageW(box, WM_VSCROLL, SB_BOTTOM, 0);
    InvalidateRect(box, NULL, TRUE);
    SendMessageW(box, EM_EMPTYUNDOBUFFER, 0, 0);
    free(w);
}

/* What the user made of it. -1 when there is no box. */
int64_t ew_box_take(uint8_t *out, size_t room) {
    if (!box) return -1;
    if (secret) {
        wchar_t key[1001] = L"";
        GetWindowTextW(box, key, 1001);
        int64_t size = ew_give(key, -1, out, room);
        SecureZeroMemory(key, sizeof key);
        return size;
    }
    GETTEXTLENGTHEX ask = {GTL_NUMCHARS | GTL_PRECISE | GTL_USECRLF, 1200};
    LRESULT n = SendMessageW(box, EM_GETTEXTLENGTHEX, (WPARAM)&ask, 0);
    if (n < 0) return -1;
    wchar_t *w = (wchar_t *)calloc((size_t)n + 2, sizeof(wchar_t));
    if (!w) return -1;
    GETTEXTEX get = {(DWORD)((size_t)n + 2) * sizeof(wchar_t), GT_USECRLF, 1200, NULL, NULL};
    SendMessageW(box, EM_GETTEXTEX, (WPARAM)&get, (LPARAM)w);
    int64_t size = ew_give(w, -1, out, room);
    free(w);
    return size;
}

void ew_box_focus(void) { if (frame && IsWindowVisible(frame)) { SetForegroundWindow(frame); SetFocus(box); } }
