/* The window that never shows: keyboard hook, suggestion strip, tray icon and hot keys.
 *
 * Two threads live here. The hook thread answers Windows for every key press, and asks Blood what to do with it. It
 * waits a moment only: when no answer comes, the key goes to the app as if we were not there. The desk thread owns the
 * strip and the tray icon. Everything that happens goes into one queue, which Blood empties with ew_next. */
#include "ew.h"

/* No console window. Blood has no setting for it. */
#pragma comment(linker, "/SUBSYSTEM:WINDOWS /ENTRY:mainCRTStartup")

#include <shellapi.h>
#include <windowsx.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>

#define MINE 0x454E444C        /* Marks our own key presses. */
#define PATIENCE 200           /* Milliseconds a key press may wait for an answer. Windows gives up after 300. */

enum { KEY = 1, FOCUS, CLICK_AWAY, CHOICE, HOTKEY, TRAY, MENU, ITEM, RELOAD, OPEN, WAKE, QUIT, TOGGLE, BALLOON, GAME };
enum { FLUSH = WM_APP + 1, SHOW, HIDE, TRAY_ICON, MENU_OPEN, SET_HOTKEY, NOTIFY, SAY, TRAY_EVENT };

/* ---- Queue ------------------------------------------------------------------------------------- */

typedef struct Event { struct Event *next; int32_t kind; int64_t n[8]; wchar_t text[16]; } Event;

static CRITICAL_SECTION gate;
static CONDITION_VARIABLE filled;
static Event *head, *tail;

static void push(int32_t kind, const int64_t *n, int count, const wchar_t *text) {
    Event *e = (Event *)calloc(1, sizeof *e);
    if (!e) return;
    e->kind = kind;
    for (int i = 0; i < count; i++) e->n[i] = n[i];
    if (text) wcsncpy(e->text, text, 15);
    EnterCriticalSection(&gate);
    if (tail) tail->next = e; else head = e;
    tail = e;
    LeaveCriticalSection(&gate);
    WakeConditionVariable(&filled);
}

static void push1(int32_t kind, int64_t a, int64_t b) { int64_t n[2] = {a, b}; push(kind, n, 2, NULL); }

void ew_wake(void) { push(WAKE, NULL, 0, NULL); }

int32_t ew_next(int64_t *n, size_t count, uint8_t *text, size_t room, int64_t *length, size_t one) {
    EnterCriticalSection(&gate);
    while (!head) SleepConditionVariableCS(&filled, &gate, INFINITE);
    Event *e = head;
    head = e->next;
    if (!head) tail = NULL;
    LeaveCriticalSection(&gate);
    for (size_t i = 0; i < count && i < 8; i++) n[i] = e->n[i];
    if (one) length[0] = ew_give(e->text, -1, text, room);
    int32_t kind = e->kind;
    free(e);
    return kind;
}

/* ---- What other threads look at ------------------------------------------------------------------ */

static volatile LONG64 now_version, now_epoch;
static volatile LONG resting, quitting;
static HANDLE paused_mark;

void ew_set_now(int64_t version, int64_t epoch) { InterlockedExchange64(&now_version, version); InterlockedExchange64(&now_epoch, epoch); }
int64_t ew_version(void) { return InterlockedCompareExchange64(&now_version, 0, 0); }
int64_t ew_epoch(void) { return InterlockedCompareExchange64(&now_epoch, 0, 0); }

/* ---- Hook thread ---------------------------------------------------------------------------------- */

static HHOOK hook;
static DWORD hook_thread;
static HANDLE hook_ready, answered;
static SRWLOCK ask_lock = SRWLOCK_INIT;
static int64_t asked;           /* The question that waits for an answer, or 0. */
static int answer;
static BYTE swallowed[256];
static int mouse_down;
static SRWLOCK batch_lock = SRWLOCK_INIT;
static INPUT *batch;
static UINT batch_count, batch_room;
static RECT strip_area;         /* On the screen; empty while the strip is hidden. */
static SRWLOCK area_lock = SRWLOCK_INIT;

static int down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

static void flush(void) {
    AcquireSRWLockExclusive(&batch_lock);
    INPUT *mine = batch;
    UINT count = batch_count;
    batch = NULL;
    batch_count = batch_room = 0;
    ReleaseSRWLockExclusive(&batch_lock);
    if (count) SendInput(count, mine, sizeof(INPUT));
    free(mine);
}

/* Each key press to send is vk | scan << 16 | flags << 32. */
static void add_keys(const uint64_t *keys, size_t n) {
    if (!n) return;
    AcquireSRWLockExclusive(&batch_lock);
    if (batch_count + n > batch_room) {
        UINT room = batch_count + (UINT)n + 64;
        INPUT *more = (INPUT *)realloc(batch, room * sizeof(INPUT));
        if (!more) { ReleaseSRWLockExclusive(&batch_lock); return; }
        batch = more;
        batch_room = room;
    }
    for (size_t i = 0; i < n; i++) {
        INPUT *in = &batch[batch_count++];
        memset(in, 0, sizeof *in);
        in->type = INPUT_KEYBOARD;
        in->ki.wVk = (WORD)(keys[i] & 0xFFFF);
        in->ki.wScan = (WORD)(keys[i] >> 16 & 0xFFFF);
        in->ki.dwFlags = (DWORD)(keys[i] >> 32);
        in->ki.dwExtraInfo = MINE;
    }
    ReleaseSRWLockExclusive(&batch_lock);
}

/* Windows wants the thread of the hook to send them, or that thread and the sender would wait for each other. */
void ew_send(const uint64_t *keys, size_t n) {
    add_keys(keys, n);
    PostThreadMessageW(hook_thread, FLUSH, 0, 0);
}

/* The keys go out before the next key press of the user does. 0 when the answer took too long: the key press has gone to
 * the app already, and nothing is sent. */
int32_t ew_answer(int64_t question, int32_t swallow, const uint64_t *keys, size_t n) {
    AcquireSRWLockExclusive(&ask_lock);
    int32_t in_time = asked == question;
    if (in_time) {
        add_keys(keys, n);
        answer = swallow;
        asked = 0;
        SetEvent(answered);
    }
    ReleaseSRWLockExclusive(&ask_lock);
    return in_time;
}

HWND ew_focus(void) {
    GUITHREADINFO gui = {sizeof gui};
    GetGUIThreadInfo(0, &gui);
    return gui.hwndFocus;
}

int64_t ew_current_layout(void) {
    HWND focus = ew_focus();
    if (!focus) focus = GetForegroundWindow();
    return (int64_t)(intptr_t)GetKeyboardLayout(GetWindowThreadProcessId(focus, NULL));
}

static int is_modifier(DWORD vk) { return (vk >= 0x10 && vk <= 0x12) || (vk >= 0xA0 && vk <= 0xA5) || vk == 0x14 || vk == 0x90 || vk == 0x91; }

static int ask(const KBDLLHOOKSTRUCT *key) {
    BYTE state[256] = {0};
    int ctrl = down(VK_CONTROL), alt = down(VK_MENU), shift = down(VK_SHIFT), win = down(VK_LWIN) || down(VK_RWIN);
    HWND focus = ew_focus();
    int64_t layout = ew_current_layout();
    wchar_t text[16] = L"";
    if (key->vkCode == VK_PACKET) text[0] = (wchar_t)key->scanCode; /* Typed by another program as plain text. */
    else if (!win && ctrl == alt) {
        if (shift) state[VK_SHIFT] = 0x80;
        if (ctrl) state[VK_CONTROL] = 0x80;
        if (alt) state[VK_MENU] = 0x80;
        if (GetKeyState(VK_CAPITAL) & 1) state[VK_CAPITAL] = 1;
        if (GetKeyState(VK_NUMLOCK) & 1) state[VK_NUMLOCK] = 1;
        text[ew_read_key(key->vkCode, key->scanCode, state, (HKL)(intptr_t)layout, text, 15)] = 0;
    }
    static int64_t last;
    int64_t question = ++last;
    ResetEvent(answered);
    AcquireSRWLockExclusive(&ask_lock);
    asked = question;
    ReleaseSRWLockExclusive(&ask_lock);
    int64_t n[8] = {question, key->vkCode, key->scanCode, swallowed[key->vkCode & 255], (int64_t)(intptr_t)focus,
                    ctrl | alt << 1 | shift << 2 | win << 3 | down(VK_LMENU) << 4 | down(VK_RMENU) << 5, layout};
    push(KEY, n, 7, text);
    WaitForSingleObject(answered, PATIENCE);
    AcquireSRWLockExclusive(&ask_lock);
    int in_time = asked != question; /* An answer that came in this very moment still counts. */
    asked = 0;
    ReleaseSRWLockExclusive(&ask_lock);
    if (!in_time) return 0;
    flush();
    return answer;
}

static LRESULT CALLBACK on_key(int code, WPARAM message, LPARAM data) {
    const KBDLLHOOKSTRUCT *key = (const KBDLLHOOKSTRUCT *)data;
    if (code == HC_ACTION && key->dwExtraInfo != MINE && !resting && !quitting) {
        BYTE vk = (BYTE)key->vkCode;
        if (message == WM_KEYDOWN || message == WM_SYSKEYDOWN) {
            if (!is_modifier(vk) && ask(key)) { swallowed[vk] = 1; return 1; }
        } else if (swallowed[vk]) { swallowed[vk] = 0; return 1; }
    }
    return CallNextHookEx(hook, code, message, data);
}

static void renew(void) {
    HHOOK fresh = SetWindowsHookExW(WH_KEYBOARD_LL, on_key, GetModuleHandleW(NULL), 0);
    if (!fresh) return;
    if (hook) UnhookWindowsHookEx(hook);
    hook = fresh;
}

static void CALLBACK on_focus(HWINEVENTHOOK h, DWORD event, HWND window, LONG object, LONG child, DWORD thread, DWORD time) {
    if (event == EVENT_OBJECT_FOCUS) {
        /* Background windows, like the one behind Windows' own suggestions, report focus they do not have. */
        DWORD from = 0, front = 0;
        GetWindowThreadProcessId(window, &from);
        GetWindowThreadProcessId(GetForegroundWindow(), &front);
        if (from != front) return;
    }
    push(FOCUS, NULL, 0, NULL);
}

static void check_click(void) {
    int pressed = 0, held = 0;
    static const int buttons[] = {VK_LBUTTON, VK_RBUTTON, VK_MBUTTON};
    for (int i = 0; i < 3; i++) {
        SHORT s = GetAsyncKeyState(buttons[i]);
        if (s & 0x8000) held = 1;
        if (s & 1) pressed = 1;
    }
    int fresh = pressed || (held && !mouse_down);
    mouse_down = held;
    if (!fresh) return;
    POINT at;
    GetCursorPos(&at);
    AcquireSRWLockShared(&area_lock);
    int over = PtInRect(&strip_area, at);
    ReleaseSRWLockShared(&area_lock);
    if (!over) push(CLICK_AWAY, NULL, 0, NULL);
}

static DWORD WINAPI hook_main(void *unused) {
    MSG m;
    PeekMessageW(&m, NULL, WM_USER, WM_USER, PM_NOREMOVE);
    renew();
    SetEvent(hook_ready);
    if (!hook) return 1;
    HWINEVENTHOOK front = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, NULL, on_focus, 0, 0, WINEVENT_SKIPOWNPROCESS);
    HWINEVENTHOOK focus = SetWinEventHook(EVENT_OBJECT_FOCUS, EVENT_OBJECT_FOCUS, NULL, on_focus, 0, 0, WINEVENT_SKIPOWNPROCESS);
    UINT_PTR clicks = SetTimer(NULL, 0, 30, NULL);
    /* Windows silently drops a hook that was ever too slow (sleep, heavy load), so renew it now and then. */
    UINT_PTR again = SetTimer(NULL, 0, 60000, NULL);
    while (GetMessageW(&m, NULL, 0, 0) > 0) {
        if (m.message == FLUSH) flush();
        else if (m.message == WM_TIMER && m.wParam == clicks) check_click();
        else if (m.message == WM_TIMER && m.wParam == again) { if (!memchr(swallowed, 1, 256)) renew(); }
        else DispatchMessageW(&m);
    }
    UnhookWindowsHookEx(hook);
    UnhookWinEvent(front);
    UnhookWinEvent(focus);
    return 0;
}

/* Everything passes while resting: the user's own choice, or a full-screen game. */
void ew_rest(int32_t on, int32_t paused) {
    InterlockedExchange(&resting, on);
    if (on) memset(swallowed, 0, sizeof swallowed);
    if (paused_mark) { if (paused) SetEvent(paused_mark); else ResetEvent(paused_mark); }
}

void ew_switch_layout(int64_t layout) {
    HWND window = ew_focus();
    PostMessageW(window ? window : GetForegroundWindow(), WM_INPUTLANGCHANGEREQUEST, 0, (LPARAM)layout);
}

/* ---- Drawing: shapes by their distance to the edge, letters by GDI -------------------------------- */

typedef struct { uint32_t *px; int w, h; } Image;

static float clamp01(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }

/* `colour` is alpha, red, green, blue; pixels are premultiplied. */
static void blend(uint32_t *p, uint32_t colour, float cover) {
    float a = (colour >> 24) / 255.0f * cover;
    if (a <= 0) return;
    float back = 1 - a, pa = (*p >> 24), pr = (*p >> 16 & 255), pg = (*p >> 8 & 255), pb = (*p & 255);
    uint32_t na = (uint32_t)(255 * a + pa * back + 0.5f), r = (uint32_t)((colour >> 16 & 255) * a + pr * back + 0.5f);
    uint32_t g = (uint32_t)((colour >> 8 & 255) * a + pg * back + 0.5f), b = (uint32_t)((colour & 255) * a + pb * back + 0.5f);
    *p = na << 24 | r << 16 | g << 8 | b;
}

static float box_distance(float x, float y, float l, float t, float r, float b, float radius) {
    float cx = (l + r) / 2, cy = (t + b) / 2, hx = (r - l) / 2 - radius, hy = (b - t) / 2 - radius;
    float dx = fabsf(x - cx) - hx, dy = fabsf(y - cy) - hy;
    float ox = dx > 0 ? dx : 0, oy = dy > 0 ? dy : 0, in = dx > dy ? dx : dy;
    return sqrtf(ox * ox + oy * oy) + (in < 0 ? in : 0) - radius;
}

/* A filled shape, or only its edge when `line` is more than 0. */
static void box(Image *im, float l, float t, float r, float b, float radius, uint32_t colour, float line) {
    int x0 = (int)floorf(l) - 2, x1 = (int)ceilf(r) + 2, y0 = (int)floorf(t) - 2, y1 = (int)ceilf(b) + 2;
    if (x0 < 0) x0 = 0;
    if (y0 < 0) y0 = 0;
    if (x1 > im->w) x1 = im->w;
    if (y1 > im->h) y1 = im->h;
    if (radius > (r - l) / 2) radius = (r - l) / 2;
    if (radius > (b - t) / 2) radius = (b - t) / 2;
    for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++) {
            float d = box_distance(x + 0.5f, y + 0.5f, l, t, r, b, radius);
            float cover = line > 0 ? clamp01(0.5f + line / 2 - fabsf(d)) : clamp01(0.5f - d);
            blend(&im->px[y * im->w + x], colour, cover);
        }
}

static HFONT font(float size, int weight) {
    return CreateFontW(-(int)(size + 0.5f), 0, 0, 0, weight, 0, 0, 0, DEFAULT_CHARSET, OUT_TT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY,
                       DEFAULT_PITCH, weight >= 600 ? L"Segoe UI Semibold" : L"Segoe UI");
}

static int text_width(HDC dc, HFONT f, const wchar_t *s) {
    SIZE size = {0};
    HGDIOBJ old = SelectObject(dc, f);
    GetTextExtentPoint32W(dc, s, (int)wcslen(s), &size);
    SelectObject(dc, old);
    return size.cx;
}

/* White on black gives how much of each pixel a letter covers. */
static void write_text(Image *im, HFONT f, const wchar_t *s, int x, int middle, uint32_t colour) {
    int w = im->w - x, h = im->h;
    if (w <= 0) return;
    BITMAPINFO info = {{sizeof(BITMAPINFOHEADER), w, -h, 1, 32, BI_RGB}};
    uint32_t *mask = NULL;
    HDC dc = CreateCompatibleDC(NULL);
    HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, (void **)&mask, NULL, 0);
    if (bitmap) {
        HGDIOBJ old = SelectObject(dc, bitmap), before = SelectObject(dc, f);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, RGB(255, 255, 255));
        TEXTMETRICW tm;
        GetTextMetricsW(dc, &tm);
        TextOutW(dc, 0, middle - (tm.tmHeight + 1) / 2, s, (int)wcslen(s));
        GdiFlush();
        for (int y = 0; y < h; y++)
            for (int i = 0; i < w; i++) {
                uint32_t v = mask[y * w + i] >> 8 & 255;
                if (v) blend(&im->px[y * im->w + x + i], colour, v / 255.0f);
            }
        SelectObject(dc, before);
        SelectObject(dc, old);
        DeleteObject(bitmap);
    }
    DeleteDC(dc);
}

static float scale_at(POINT at) {
    typedef HRESULT(WINAPI * Dpi)(HMONITOR, int, UINT *, UINT *);
    static Dpi dpi;
    if (!dpi) { HMODULE m = LoadLibraryW(L"shcore.dll"); if (m) dpi = (Dpi)(void *)GetProcAddress(m, "GetDpiForMonitor"); }
    UINT x = 96, y = 96;
    if (dpi && dpi(MonitorFromPoint(at, MONITOR_DEFAULTTONEAREST), 0, &x, &y) != S_OK) x = 96;
    return x / 96.0f;
}

/* ---- The strip ------------------------------------------------------------------------------------- */

typedef struct {
    int64_t id;
    int count, highlighted, below, own; /* `own`: the first choice that is not a word, such as "Add". */
    RECT caret;
    POINT anchor;
    uint32_t back, border, text, muted, accent, on_accent, hover, key;
    wchar_t words[4][160], hint[24], arrows[8], notice[160], said[240];
} Strip;

static HWND desk, strip_window, label;
static Strip now;
static RECT chips[4];
static int hovered = -1, strip_open;
static wchar_t told[240];

static void upload(HWND window, Image *im, int x, int y) {
    BITMAPINFO info = {{sizeof(BITMAPINFOHEADER), im->w, -im->h, 1, 32, BI_RGB}};
    uint32_t *px = NULL;
    HDC screen = GetDC(NULL), dc = CreateCompatibleDC(screen);
    HBITMAP bitmap = CreateDIBSection(dc, &info, DIB_RGB_COLORS, (void **)&px, NULL, 0);
    if (bitmap) {
        memcpy(px, im->px, (size_t)im->w * im->h * 4);
        HGDIOBJ old = SelectObject(dc, bitmap);
        POINT at = {x, y}, from = {0, 0};
        SIZE size = {im->w, im->h};
        BLENDFUNCTION mix = {AC_SRC_OVER, 0, 255, AC_SRC_ALPHA};
        UpdateLayeredWindow(window, screen, &at, &size, dc, &from, 0, &mix, ULW_ALPHA);
        SelectObject(dc, old);
        DeleteObject(bitmap);
    }
    DeleteDC(dc);
    ReleaseDC(NULL, screen);
}

static int draw(const Strip *s, int over, float scale, Image *im) {
    int shadow = (int)(10 * scale), edge = (int)(4 * scale), tall = (int)(28 * scale), side = (int)(11 * scale), x = shadow + edge;
    HFONT normal = font(14 * scale, 400), tiny = font(11 * scale, 400);
    HDC dc = CreateCompatibleDC(NULL);
    int widths[4], has_hint = s->hint[0] != 0, hint_width = text_width(dc, tiny, s->hint) + (int)(10 * scale);
    for (int i = 0; i < s->count; i++) {
        widths[i] = text_width(dc, normal, s->words[i]);
        int w = widths[i] + 2 * side + (has_hint && i == s->highlighted ? hint_width + (int)(4 * scale) : 0);
        SetRect(&chips[i], x, shadow + edge, x + w, shadow + edge + tall);
        x += w + (int)(2 * scale);
    }
    int arrows = text_width(dc, tiny, s->arrows) + (int)(10 * scale), notice_at = 0;
    if (s->count > 1) x += arrows + (int)(8 * scale);
    notice_at = x + (int)(6 * scale);
    if (s->notice[0]) x = notice_at + text_width(dc, tiny, s->notice) + (int)(10 * scale);
    DeleteDC(dc);

    im->w = x - (int)(2 * scale) + edge + shadow;
    im->h = tall + 2 * edge + 2 * shadow;
    im->px = (uint32_t *)calloc((size_t)im->w * im->h, 4);
    if (im->px) {
        float l = (float)shadow, t = (float)shadow, r = (float)(im->w - shadow), b = (float)(im->h - shadow), radius = 8 * scale;
        for (int i = shadow; i > 0; i--) {
            float grow = i * 0.8f;
            int alpha = (int)(5 / scale);
            box(im, l - grow, t + 2 * scale - grow, r + grow, b + 2 * scale + grow, radius + grow, (uint32_t)(alpha < 1 ? 1 : alpha) << 24, 0);
        }
        box(im, l, t, r, b, radius, s->back, 0);
        box(im, l, t, r, b, radius, s->border, scale > 1 ? scale : 1);
        int middle = shadow + edge + tall / 2;
        float key_height = 17 * scale;
        for (int i = 0; i < s->count; i++) {
            RECT c = chips[i];
            int on = i == s->highlighted;
            if (on || i == over) box(im, (float)c.left, (float)c.top, (float)c.right, (float)c.bottom, 5 * scale, on ? s->accent : s->hover, 0);
            write_text(im, normal, s->words[i], c.left + side, middle, on ? s->on_accent : i >= s->own ? s->muted : s->text);
            if (!on || !has_hint) continue;
            float kx = c.left + side + widths[i] + 8 * scale;
            box(im, kx, middle - key_height / 2, kx + hint_width, middle + key_height / 2, 4 * scale, s->key, 0);
            write_text(im, tiny, s->hint, (int)(kx + 5 * scale), middle, s->on_accent);
        }
        if (s->count > 1) { /* Shows which keys reach the other words. */
            float kx = chips[s->count - 1].right + 5 * scale;
            box(im, kx, middle - key_height / 2, kx + arrows, middle + key_height / 2, 4 * scale, s->hover, 0);
            box(im, kx, middle - key_height / 2, kx + arrows, middle + key_height / 2, 4 * scale, s->border, scale > 1 ? scale : 1);
            write_text(im, tiny, s->arrows, (int)(kx + 5 * scale), middle, s->muted);
        }
        if (s->notice[0]) write_text(im, tiny, s->notice, notice_at, middle, s->muted);
    }
    DeleteObject(normal);
    DeleteObject(tiny);
    return shadow;
}

static void redraw(void) {
    float scale = scale_at(now.anchor);
    Image im = {0};
    int shadow = draw(&now, hovered, scale, &im);
    if (!im.px) return;
    MONITORINFO screen = {sizeof screen};
    GetMonitorInfoW(MonitorFromPoint(now.anchor, MONITOR_DEFAULTTONEAREST), &screen);
    int gap = (int)(6 * scale), w = im.w - 2 * shadow, h = im.h - 2 * shadow, x = now.anchor.x - (int)(12 * scale);
    if (x > screen.rcWork.right - w) x = screen.rcWork.right - w;
    if (x < screen.rcWork.left) x = screen.rcWork.left;
    int y = now.caret.top - h - gap;
    if ((now.below && now.caret.bottom + gap + h <= screen.rcWork.bottom) || y < screen.rcWork.top) y = now.caret.bottom + gap;
    AcquireSRWLockExclusive(&area_lock);
    SetRect(&strip_area, x, y, x + w, y + h);
    ReleaseSRWLockExclusive(&area_lock);
    upload(strip_window, &im, x - shadow, y - shadow);
    free(im.px);
}

/* Screen readers read this. Nothing happens when none is running. */
static void say(void) {
    KillTimer(desk, 1);
    if (!strip_open || !now.said[0] || !wcscmp(now.said, told)) return;
    wcscpy(told, now.said);
    SetWindowTextW(label, now.said);
    NotifyWinEvent(0x8019, label, OBJID_CLIENT, 0);
}

static int chip_at(int x, int y) {
    POINT p = {x, y};
    for (int i = 0; i < now.count; i++) if (PtInRect(&chips[i], p)) return i;
    return -1;
}

static LRESULT CALLBACK strip_proc(HWND w, UINT m, WPARAM a, LPARAM b) {
    int over;
    switch (m) {
    case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
    case WM_MOUSEMOVE:
        over = chip_at(GET_X_LPARAM(b), GET_Y_LPARAM(b));
        if (over != hovered && strip_open) {
            TRACKMOUSEEVENT track = {sizeof track, TME_LEAVE, w, 0};
            TrackMouseEvent(&track);
            hovered = over;
            redraw();
        }
        return 0;
    case WM_MOUSELEAVE:
        if (hovered >= 0 && strip_open) { hovered = -1; redraw(); }
        return 0;
    case WM_SETCURSOR: SetCursor(LoadCursorW(NULL, hovered >= 0 ? (LPCWSTR)IDC_HAND : (LPCWSTR)IDC_ARROW)); return TRUE;
    case WM_LBUTTONUP:
        over = chip_at(GET_X_LPARAM(b), GET_Y_LPARAM(b));
        if (over >= 0 && strip_open) push1(CHOICE, now.id, over);
        return 0;
    }
    return DefWindowProcW(w, m, a, b);
}

static void copy(wchar_t *to, size_t room, const wchar_t *from) { wcsncpy(to, from, room - 1); to[room - 1] = 0; }

/* n: id, words, highlighted, below, own, anchor x, anchor y, caret top, caret bottom, speak at once.
 * text, one line each: up to four words, then hint, arrows, notice and what a screen reader says. */
void ew_strip(const int64_t *n, size_t count, const uint32_t *colours, size_t colour_count, const uint8_t *text, size_t length) {
    Strip *s = (Strip *)calloc(1, sizeof *s);
    wchar_t *all = ew_wide(text, length);
    if (!s || !all || count < 10 || colour_count < 8) { free(s); free(all); return; }
    s->id = n[0];
    s->count = n[1] < 1 ? 1 : n[1] > 4 ? 4 : (int)n[1];
    s->highlighted = (int)n[2];
    s->below = (int)n[3];
    s->own = (int)n[4];
    s->anchor.x = (LONG)n[5];
    s->anchor.y = (LONG)n[6];
    s->caret.top = (LONG)n[7];
    s->caret.bottom = (LONG)n[8];
    memcpy(&s->back, colours, 8 * sizeof(uint32_t));
    int line = 0;
    for (wchar_t *at = all; at; line++) {
        wchar_t *end = wcschr(at, L'\n');
        if (end) *end = 0;
        if (line < s->count) copy(s->words[line], 160, at);
        else if (line == s->count) copy(s->hint, 24, at);
        else if (line == s->count + 1) copy(s->arrows, 8, at);
        else if (line == s->count + 2) copy(s->notice, 160, at);
        else if (line == s->count + 3) copy(s->said, 240, at);
        at = end ? end + 1 : NULL;
    }
    free(all);
    if (!PostMessageW(desk, SHOW, (WPARAM)n[9], (LPARAM)s)) free(s);
}

void ew_strip_hide(void) { PostMessageW(desk, HIDE, 0, 0); }

/* ---- Tray icon ---------------------------------------------------------------------------------------- */

static NOTIFYICONDATAW tray = {sizeof tray};
static HICON icons[2];
static UINT taskbar_created;
static wchar_t tray_tip[128] = L"Endless Write";
static int tray_on = 1;

/* The tile of the app: lines of text and a caret. */
HICON ew_icon(int size, int on) {
    Image im = {(uint32_t *)calloc((size_t)size * size, 4), size, size};
    if (!im.px) return NULL;
    float s = (float)size, w = s * 0.05f;
    for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++) {
            float d = box_distance(x + 0.5f, y + 0.5f, 0, 0, s, s, s * 0.24f), at = (x + y) / (2 * s);
            int r = on ? 74 + (int)(30 * at) : 120 - (int)(22 * at), g = on ? 124 - (int)(50 * at) : 122 - (int)(22 * at), b = on ? 255 - (int)(23 * at) : 134 - (int)(22 * at);
            blend(&im.px[y * size + x], 0xFF000000u | r << 16 | g << 8 | b, clamp01(0.5f - d));
        }
    box(&im, s * 0.72f - w, s * 0.24f - w, s * 0.72f + w, s * 0.76f + w, w, 0xFFFFFFFF, 0);
    box(&im, s * 0.24f - w, s * 0.42f - w, s * 0.52f + w, s * 0.42f + w, w, 0xFFFFFFFF, 0);
    box(&im, s * 0.24f - w, s * 0.62f - w, s * 0.44f + w, s * 0.62f + w, w, 0xFFFFFFFF, 0);
    BITMAPINFO info = {{sizeof(BITMAPINFOHEADER), size, -size, 1, 32, BI_RGB}};
    uint32_t *px = NULL;
    ICONINFO icon = {TRUE};
    icon.hbmColor = CreateDIBSection(NULL, &info, DIB_RGB_COLORS, (void **)&px, NULL, 0);
    icon.hbmMask = CreateBitmap(size, size, 1, 1, NULL);
    HICON made = NULL;
    if (icon.hbmColor) { memcpy(px, im.px, (size_t)size * size * 4); made = CreateIconIndirect(&icon); }
    DeleteObject(icon.hbmColor);
    DeleteObject(icon.hbmMask);
    free(im.px);
    return made;
}

static void show_tray(DWORD action) {
    tray.hWnd = desk;
    tray.uID = 1;
    tray.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
    tray.uCallbackMessage = TRAY_EVENT;
    tray.hIcon = icons[tray_on];
    copy(tray.szTip, 128, tray_tip);
    Shell_NotifyIconW(action, &tray);
}

void ew_tray(int32_t on, const uint8_t *tip, size_t n) {
    wchar_t *text = ew_wide(tip, n);
    if (text && !PostMessageW(desk, TRAY_ICON, (WPARAM)on, (LPARAM)text)) free(text);
}

/* The first line is the title. */
void ew_notify(const uint8_t *text, size_t n) {
    wchar_t *all = ew_wide(text, n);
    if (all && !PostMessageW(desk, NOTIFY, 0, (LPARAM)all)) free(all);
}

/* One item on each line: a mark ("x" ticked, "*" bold, "-" a line between, "." nothing) and its text. */
void ew_menu(const uint8_t *items, size_t n) {
    wchar_t *all = ew_wide(items, n);
    if (all && !PostMessageW(desk, MENU_OPEN, 0, (LPARAM)all)) free(all);
}

static void open_menu(wchar_t *all) {
    HMENU menu = CreatePopupMenu();
    int id = 0;
    wchar_t *next = NULL;
    for (wchar_t *line = wcstok(all, L"\n", &next); line; line = wcstok(NULL, L"\n", &next)) {
        id++;
        if (line[0] == L'-') AppendMenuW(menu, MF_SEPARATOR, 0, NULL);
        else AppendMenuW(menu, MF_STRING | (line[0] == L'x' ? MF_CHECKED : 0), (UINT_PTR)id, line + 1);
        if (line[0] == L'*') SetMenuDefaultItem(menu, (UINT)id, FALSE);
    }
    POINT at;
    GetCursorPos(&at);
    SetForegroundWindow(desk); /* Or it would stay open after a click somewhere else. */
    int chosen = TrackPopupMenu(menu, TPM_RETURNCMD | TPM_RIGHTBUTTON, at.x, at.y, 0, desk, NULL);
    PostMessageW(desk, WM_NULL, 0, 0);
    DestroyMenu(menu);
    if (chosen) push1(ITEM, chosen, 0);
}

/* 0 when another program has these keys. No keys: only takes the old ones back. */
int32_t ew_hotkey(int32_t id, uint32_t modifiers, uint32_t vk) { return (int32_t)SendMessageW(desk, SET_HOTKEY, (WPARAM)id, (LPARAM)(modifiers << 16 | vk)); }

/* ---- Games ------------------------------------------------------------------------------------------------ */

static volatile LONG watch_games;

void ew_watch_games(int32_t on) { InterlockedExchange(&watch_games, on); }

static DWORD WINAPI games_main(void *unused) {
    int playing = 0;
    for (;;) {
        int now_playing = watch_games && ew_game();
        if (now_playing != playing) { playing = now_playing; push1(GAME, playing, 0); }
        Sleep(500);
    }
}

/* ---- Desk thread ------------------------------------------------------------------------------------------ */

static LRESULT CALLBACK desk_proc(HWND w, UINT m, WPARAM a, LPARAM b) {
    if (m == taskbar_created && m) { show_tray(NIM_ADD); return 0; }
    switch (m) {
    case SHOW:
        now = *(Strip *)b;
        free((void *)b);
        hovered = -1;
        redraw();
        strip_open = 1;
        SetWindowPos(strip_window, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        /* Typing changes the words with every letter, so a screen reader only hears those that stay a moment. */
        if (a) say(); else SetTimer(w, 1, 500, NULL);
        return 0;
    case HIDE:
        strip_open = 0;
        told[0] = 0;
        KillTimer(w, 1);
        ShowWindow(strip_window, SW_HIDE);
        AcquireSRWLockExclusive(&area_lock);
        SetRectEmpty(&strip_area);
        ReleaseSRWLockExclusive(&area_lock);
        return 0;
    case WM_TIMER: say(); return 0;
    case WM_HOTKEY: push1(HOTKEY, (int64_t)a, 0); return 0;
    case TRAY_ICON:
        tray_on = a != 0;
        copy(tray_tip, 128, (wchar_t *)b);
        free((void *)b);
        show_tray(NIM_MODIFY);
        return 0;
    case TRAY_EVENT:
        if (b == WM_LBUTTONUP) push(TRAY, NULL, 0, NULL);
        else if (b == WM_RBUTTONUP) push(MENU, NULL, 0, NULL);
        else if (b == NIN_BALLOONUSERCLICK) push(BALLOON, NULL, 0, NULL);
        return 0;
    case MENU_OPEN: open_menu((wchar_t *)b); free((void *)b); return 0;
    case NOTIFY: {
        wchar_t *title = (wchar_t *)b, *text = wcschr(title, L'\n');
        if (text) *text++ = 0;
        tray.uFlags = NIF_INFO;
        copy(tray.szInfoTitle, 64, title);
        copy(tray.szInfo, 256, text ? text : L"");
        tray.dwInfoFlags = NIIF_NONE;
        Shell_NotifyIconW(NIM_MODIFY, &tray);
        free(title);
        return 0;
    }
    case SET_HOTKEY:
        UnregisterHotKey(w, (int)a);
        return b ? RegisterHotKey(w, (int)a, (UINT)(b >> 16) | MOD_NOREPEAT, (UINT)(b & 0xFFFF)) != 0 : 1;
    case WM_CLOSE: DestroyWindow(w); return 0;
    case WM_DESTROY: Shell_NotifyIconW(NIM_DELETE, &tray); PostQuitMessage(0); return 0;
    }
    return DefWindowProcW(w, m, a, b);
}

static HANDLE desk_ready;

static DWORD WINAPI desk_main(void *unused) {
    HINSTANCE me = GetModuleHandleW(NULL);
    WNDCLASSW hidden = {0, desk_proc, 0, 0, me, NULL, NULL, NULL, NULL, L"EndlessBloodDesk"};
    WNDCLASSW strip = {0, strip_proc, 0, 0, me, NULL, NULL, NULL, NULL, L"EndlessBloodStrip"};
    RegisterClassW(&hidden);
    RegisterClassW(&strip);
    taskbar_created = RegisterWindowMessageW(L"TaskbarCreated");
    desk = CreateWindowExW(0, hidden.lpszClassName, L"Endless Write desk", 0, 0, 0, 0, 0, NULL, NULL, me, NULL);
    strip_window = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST, strip.lpszClassName, L"Endless Write suggestions",
                                   WS_POPUP, 0, 0, 1, 1, NULL, NULL, me, NULL);
    label = CreateWindowExW(0, L"STATIC", L"", WS_CHILD | WS_VISIBLE | SS_NOPREFIX, 0, 0, 1, 1, strip_window, NULL, me, NULL);
    ew_live_region(label);
    icons[0] = ew_icon(32, 0);
    icons[1] = ew_icon(32, 1);
    show_tray(NIM_ADD);
    SetEvent(desk_ready);
    MSG m;
    while (GetMessageW(&m, NULL, 0, 0) > 0) { TranslateMessage(&m); DispatchMessageW(&m); }
    return 0;
}

/* ---- Other processes --------------------------------------------------------------------------------------- */

static HANDLE signals[4]; /* Open the settings, read the files again, on or off, stop. */

static HANDLE named(const wchar_t *name, const wchar_t *what, BOOL manual) {
    wchar_t full[128];
    wsprintfW(full, L"Local\\%.80s.%s", name, what);
    return CreateEventW(NULL, manual, FALSE, full);
}

static DWORD WINAPI signals_main(void *unused) {
    static const int32_t kinds[] = {OPEN, RELOAD, TOGGLE, QUIT};
    for (;;) {
        DWORD which = WaitForMultipleObjects(4, signals, FALSE, INFINITE);
        if (which >= WAIT_OBJECT_0 + 4) return 1;
        push(kinds[which - WAIT_OBJECT_0], NULL, 0, NULL);
    }
}

static const wchar_t *const WHAT[] = {L"Open", L"Reload", L"Toggle", L"Quit"};

/* Tells the running app something: 0 open the settings, 1 read the files again, 2 on or off, 3 stop. 0 when it is not running. */
int32_t ew_signal(const uint8_t *name, size_t n, int32_t what) {
    wchar_t *wide = ew_wide(name, n), full[128];
    if (!wide || what < 0 || what > 3) { free(wide); return 0; }
    wsprintfW(full, L"Local\\%.80s.%s", wide, WHAT[what]);
    free(wide);
    HANDLE e = OpenEventW(EVENT_MODIFY_STATE, FALSE, full);
    if (!e) return 0;
    if (what == 0) AllowSetForegroundWindow(ASFW_ANY);
    SetEvent(e);
    CloseHandle(e);
    return 1;
}

/* What the running app is doing: 0 not running, 1 on, 2 off. */
int32_t ew_running(const uint8_t *name, size_t n) {
    wchar_t *wide = ew_wide(name, n), full[128];
    if (!wide) return 0;
    wsprintfW(full, L"Local\\%.80s.Paused", wide);
    free(wide);
    HANDLE e = OpenEventW(SYNCHRONIZE, FALSE, full);
    if (!e) return 0;
    int32_t state = WaitForSingleObject(e, 0) == WAIT_OBJECT_0 ? 2 : 1;
    CloseHandle(e);
    return state;
}

/* 1 when started, 0 when the app is running already, less than 0 when Windows refuses. */
int32_t ew_start(const uint8_t *name, size_t n) {
    wchar_t *wide = ew_wide(name, n), full[128];
    if (!wide) return -1;
    wsprintfW(full, L"Local\\%.80s", wide);
    HANDLE only = CreateMutexW(NULL, TRUE, full);
    if (!only || GetLastError() == ERROR_ALREADY_EXISTS) { free(wide); return 0; }
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    InitializeCriticalSection(&gate);
    InitializeConditionVariable(&filled);
    for (int i = 0; i < 4; i++) signals[i] = named(wide, WHAT[i], FALSE);
    paused_mark = named(wide, L"Paused", TRUE);
    free(wide);
    answered = CreateEventW(NULL, FALSE, FALSE, NULL);
    hook_ready = CreateEventW(NULL, TRUE, FALSE, NULL);
    desk_ready = CreateEventW(NULL, TRUE, FALSE, NULL);
    CloseHandle(CreateThread(NULL, 0, desk_main, NULL, 0, NULL));
    WaitForSingleObject(desk_ready, INFINITE);
    HANDLE keys = CreateThread(NULL, 0, hook_main, NULL, 0, &hook_thread);
    SetThreadPriority(keys, THREAD_PRIORITY_HIGHEST);
    CloseHandle(keys);
    WaitForSingleObject(hook_ready, INFINITE);
    if (!hook) return -2;
    CloseHandle(CreateThread(NULL, 0, signals_main, NULL, 0, NULL));
    CloseHandle(CreateThread(NULL, 0, games_main, NULL, 0, NULL));
    return 1;
}

/* Ends the program. */
void ew_stop(void) {
    InterlockedExchange(&quitting, 1);
    PostThreadMessageW(hook_thread, WM_QUIT, 0, 0);
    SendMessageW(desk, WM_CLOSE, 0, 0);
    ExitProcess(0);
}
