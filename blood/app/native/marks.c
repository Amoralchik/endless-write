/* Mistakes in the text box somebody writes in: reading all of its text, finding where a word is on the screen, and
 * replacing it. Everything goes through accessibility, on the one thread that looks for mistakes. The underlines and the
 * card are drawn in desk.c. */
#define COBJMACROS
#include "ew.h"
#include <objbase.h>
#include <oleauto.h>
/* This header defines its numbers in every file that includes it, and field.c has them already. */
#pragma clang attribute push(__attribute__((internal_linkage)), apply_to = variable(is_global))
#include <uiautomationclient.h>
#pragma clang attribute pop
#include <math.h>
#include <stdlib.h>
#include <string.h>

static const IID TEXT_IID = {0x32eba289, 0x3583, 0x42c9, {0x9c, 0x59, 0x3b, 0x6d, 0x9a, 0x1e, 0x9b, 0x6a}};
static const IID VALUE_IID = {0xa94cd8b1, 0x0844, 0x4cd6, {0x9d, 0x2d, 0x64, 0x05, 0x37, 0xab, 0x39, 0xe9}};

#define AROUND 12 /* Characters next to a word that tell it from the same word elsewhere. */

/* What was read last. Only this thread uses it. */
static IUIAutomationTextPattern *pattern;
static wchar_t *text;
static int length;
static RECT inside;
static HWND classic; /* An old-style edit box, which answers directly instead. */

static void let_go(void) {
    if (pattern) IUIAutomationTextPattern_Release(pattern);
    pattern = NULL;
    free(text);
    text = NULL;
    length = 0;
    classic = NULL;
}

void ew_marks_forget(void) { let_go(); }

/* The address bar of a browser is a text box too, but nobody writes sentences there. */
static int is_address(IUIAutomationElement *box) {
    BSTR kind = NULL, id = NULL;
    IUIAutomationElement_get_CurrentClassName(box, &kind);
    IUIAutomationElement_get_CurrentAutomationId(box, &id);
    int yes = (kind && !wcsncmp(kind, L"Omnibox", 7)) || (id && !wcscmp(id, L"urlbar-input"));
    SysFreeString(kind);
    SysFreeString(id);
    return yes;
}

static int hash_of(IUIAutomationElement *box, int64_t *out) {
    SAFEARRAY *id = NULL;
    LONG low = 0, high = -1, part;
    uint64_t hash = 1469598103934665603ull;
    if (FAILED(IUIAutomationElement_GetRuntimeId(box, &id)) || !id) return 0;
    SafeArrayGetLBound(id, 1, &low);
    SafeArrayGetUBound(id, 1, &high);
    for (LONG i = low; i <= high; i++) if (SUCCEEDED(SafeArrayGetElement(id, &i, &part))) hash = (hash ^ (uint32_t)part) * 1099511628211ull;
    SafeArrayDestroy(id);
    *out = (int64_t)(hash >> 1);
    return 1;
}

static int is_empty(IUIAutomationTextRange *r) {
    int order = 1;
    IUIAutomationTextRange_CompareEndpoints(r, TextPatternRangeEndpoint_Start, r, TextPatternRangeEndpoint_End, &order);
    return order == 0;
}

static IUIAutomationTextRange *selection(void) {
    IUIAutomationTextRangeArray *all = NULL;
    IUIAutomationTextRange *r = NULL;
    int count = 0;
    if (!pattern || FAILED(IUIAutomationTextPattern_GetSelection(pattern, &all)) || !all) return NULL;
    IUIAutomationTextRangeArray_get_Length(all, &count);
    if (count == 1) IUIAutomationTextRangeArray_GetElement(all, 0, &r);
    IUIAutomationTextRangeArray_Release(all);
    return r;
}

/* ---- Old-style edit boxes ------------------------------------------------------------------------------ */

static int tell(UINT message, WPARAM a, LPARAM b, DWORD_PTR *answer) { return SendMessageTimeoutW(classic, message, a, b, SMTO_ABORTIFHUNG, 150, answer) != 0; }

/* -6 when it is another kind of box. */
static int64_t read_classic(HWND box, int32_t limit, int64_t *n, uint8_t *out, size_t room) {
    wchar_t type[256];
    DWORD_PTR answer = 0;
    DWORD from = 0, to = 0;
    if (!box || !GetClassNameW(box, type, 256)) return -6;
    CharUpperW(type);
    if (wcscmp(type, L"EDIT") && wcscmp(type, L"TEDIT") && wcscmp(type, L"TMEMO") && wcsncmp(type, L"WINDOWSFORMS10.EDIT.", 20)) return -6;
    LONG style = GetWindowLongW(box, GWL_STYLE);
    classic = box;
    /* If it does not answer, assume the worst. */
    if ((style & ES_PASSWORD) || !tell(EM_GETPASSWORDCHAR, 0, 0, &answer) || answer) return -2;
    if (style & ES_READONLY) return -4;
    if (!tell(WM_GETTEXTLENGTH, 0, 0, &answer) || answer > (DWORD_PTR)limit) return -5;
    text = (wchar_t *)calloc((size_t)limit + 2, sizeof(wchar_t));
    if (!text || !tell(WM_GETTEXT, (WPARAM)limit + 1, (LPARAM)text, &answer)) return -3;
    length = (int)wcslen(text);
    if (!tell(EM_GETSEL, (WPARAM)&from, (LPARAM)&to, &answer) || to > (DWORD)length) return -3;
    n[0] = (int64_t)(intptr_t)box;
    n[2] = 0;
    for (DWORD i = 0; i < from; i++) if (!IS_LOW_SURROGATE(text[i])) n[2]++;
    n[3] = from != to;
    RECT area;
    if (GetClientRect(box, &area)) { MapWindowPoints(box, NULL, (POINT *)&area, 2); inside = area; }
    return ew_give(text, length, out, room);
}

static int point_of(int i, POINT *at) {
    DWORD_PTR answer = 0;
    if (!tell(EM_POSFROMCHAR, (WPARAM)i, 0, &answer) || (DWORD)answer == 0xFFFFFFFF) return 0;
    at->x = (short)LOWORD(answer);
    at->y = (short)HIWORD(answer);
    return 1;
}

static void place_classic(int from, int to, const RECT *frame, int64_t *out) {
    GUITHREADINFO gui = {sizeof gui};
    GetGUIThreadInfo(GetWindowThreadProcessId(classic, NULL), &gui);
    int high = gui.hwndCaret == classic ? gui.rcCaret.bottom - gui.rcCaret.top : 0, used = 0;
    POINT a, b, last;
    if (high < 6 || !point_of(from, &a)) return;
    while (from < to && used < 2) {
        /* As far as it goes on the same line. */
        int end = from + 1;
        while (end < to && point_of(end, &b) && b.y == a.y) end++;
        if (!point_of(end - 1, &last)) return;
        /* After the last letter of a line there is no place to ask for. */
        int right = point_of(end, &b) && b.y == a.y ? b.x : gui.rcCaret.left > last.x && gui.rcCaret.top == a.y && end == length ? gui.rcCaret.left : last.x + high * 9 / 20;
        RECT r = {a.x, a.y, right, a.y + high};
        MapWindowPoints(classic, NULL, (POINT *)&r, 2);
        if (IntersectRect(&r, &r, frame) && IntersectRect(&r, &r, &inside) && r.bottom - r.top > high * 2 / 3) {
            out[used * 4] = r.left;
            out[used * 4 + 1] = r.top;
            out[used * 4 + 2] = r.right;
            out[used * 4 + 3] = r.bottom;
            used++;
        }
        from = end;
        if (from < to && !point_of(from, &a)) return;
    }
}

/* ---- Reading and finding --------------------------------------------------------------------------------- */

/* Reads the text box with the keyboard. n: box, window, caret (or -1), whether text is selected.
 * Less than 0 when there is nothing to correct: -1 no box, -2 a password or an address, -3 no text to read, -4 cannot be
 * changed, -5 too long. */
int64_t ew_marks_read(int32_t limit, int64_t *n, size_t count, uint8_t *out, size_t room) {
    IUIAutomation *a = ew_automation();
    IUIAutomationElement *box = NULL;
    IUIAutomationTextRange *all = NULL, *caret = NULL, *before = NULL;
    IUIAutomationValuePattern *value = NULL;
    BSTR raw = NULL, early = NULL;
    BOOL secret = TRUE, read_only = FALSE;
    CONTROLTYPEID type = 0;
    int64_t result = -1;
    let_go();
    if (count < 4) return -1;
    memset(n, 0, count * sizeof *n);
    n[1] = (int64_t)(intptr_t)GetForegroundWindow();
    n[2] = -1;
    result = read_classic(ew_focus(), limit, n, out, room);
    if (result != -6) { if (result < 0) let_go(); return result; }
    result = -1;
    if (!a || FAILED(IUIAutomation_GetFocusedElement(a, &box)) || !box) return -1;
    if (FAILED(IUIAutomationElement_get_CurrentIsPassword(box, &secret)) || secret || is_address(box)) { result = -2; goto done; }
    IUIAutomationElement_get_CurrentControlType(box, &type);
    if (SUCCEEDED(IUIAutomationElement_GetCurrentPatternAs(box, UIA_ValuePatternId, &VALUE_IID, (void **)&value)) && value) IUIAutomationValuePattern_get_CurrentIsReadOnly(value, &read_only);
    result = -4;
    if (read_only) goto done;
    result = -3;
    if (FAILED(IUIAutomationElement_GetCurrentPatternAs(box, UIA_TextPatternId, &TEXT_IID, (void **)&pattern)) || !pattern) goto done;
    if (FAILED(IUIAutomationTextPattern_get_DocumentRange(pattern, &all)) || !all) goto done;
    caret = selection();
    if (type != UIA_EditControlTypeId) {
        /* Rich editors without a proper role still say whether their text can be changed. */
        VARIANT locked;
        VariantInit(&locked);
        int editable = caret && SUCCEEDED(IUIAutomationTextRange_GetAttributeValue(caret, UIA_IsReadOnlyAttributeId, &locked)) && locked.vt == VT_BOOL && !locked.boolVal;
        VariantClear(&locked);
        if (!editable) { result = -4; goto done; }
    }
    result = -5;
    if (FAILED(IUIAutomationTextRange_GetText(all, limit + 1, &raw)) || (raw && (int)SysStringLen(raw) > limit)) goto done;
    length = raw ? (int)SysStringLen(raw) : 0;
    text = (wchar_t *)calloc((size_t)length + 1, sizeof(wchar_t));
    if (!text) { length = 0; goto done; }
    if (raw) memcpy(text, raw, (size_t)length * sizeof(wchar_t));
    for (int i = 0; i < length; i++) if (!text[i]) text[i] = L' ';
    hash_of(box, &n[0]);
    if (FAILED(IUIAutomationElement_get_CurrentBoundingRectangle(box, &inside))) SetRectEmpty(&inside);
    if (caret) {
        n[3] = !is_empty(caret);
        if (SUCCEEDED(IUIAutomationTextRange_Clone(all, &before)) && before &&
            SUCCEEDED(IUIAutomationTextRange_MoveEndpointByRange(before, TextPatternRangeEndpoint_End, caret, TextPatternRangeEndpoint_Start)) &&
            SUCCEEDED(IUIAutomationTextRange_GetText(before, limit + 1, &early))) {
            n[2] = 0;
            for (UINT i = 0; early && i < SysStringLen(early); i++) if (!IS_LOW_SURROGATE(early[i])) n[2]++;
        }
    }
    result = ew_give(text, length, out, room);
done:
    if (result < 0) let_go();
    SysFreeString(raw);
    SysFreeString(early);
    if (value) IUIAutomationValuePattern_Release(value);
    if (before) IUIAutomationTextRange_Release(before);
    if (caret) IUIAutomationTextRange_Release(caret);
    if (all) IUIAutomationTextRange_Release(all);
    IUIAutomationElement_Release(box);
    return result;
}

/* From a place counted in whole characters to one in UTF-16 units. */
static int unit_of(int64_t character) {
    int i = 0;
    while (character > 0 && i < length) { i += IS_HIGH_SURROGATE(text[i]) && i + 1 < length ? 2 : 1; character--; }
    return i;
}

/* How many times the caret would move: a line break and an emoji count as one. */
static int steps(int from, int to) {
    int n = 0;
    for (int i = from; i < to; i++) if (!(text[i] == L'\r' && i + 1 < length && text[i + 1] == L'\n') && !IS_LOW_SURROGATE(text[i])) n++;
    return n;
}

static int says(IUIAutomationTextRange *r, int from, int to) {
    BSTR got = NULL;
    int same = SUCCEEDED(IUIAutomationTextRange_GetText(r, to - from + 8, &got)) && got && (int)SysStringLen(got) == to - from && !wcsncmp(got, text + from, (size_t)(to - from));
    SysFreeString(got);
    return same;
}

/* A piece of the text, or NULL when the app gives something else for it. */
static IUIAutomationTextRange *find(int from, int to) {
    IUIAutomationTextRange *all = NULL, *r = NULL;
    int moved = 0;
    if (!pattern || from >= to || FAILED(IUIAutomationTextPattern_get_DocumentRange(pattern, &all)) || !all) return NULL;
    if (SUCCEEDED(IUIAutomationTextRange_Clone(all, &r)) && r) {
        IUIAutomationTextRange_MoveEndpointByRange(r, TextPatternRangeEndpoint_End, all, TextPatternRangeEndpoint_Start);
        IUIAutomationTextRange_MoveEndpointByUnit(r, TextPatternRangeEndpoint_End, TextUnit_Character, steps(0, to), &moved);
        IUIAutomationTextRange_MoveEndpointByUnit(r, TextPatternRangeEndpoint_Start, TextUnit_Character, steps(0, from), &moved);
        if (says(r, from, to)) { IUIAutomationTextRange_Release(all); return r; }
        IUIAutomationTextRange_Release(r);
        r = NULL;
    }
    /* Apps do not agree on what a character is. Look for the word together with what is around it. */
    int a = from, b = to;
    while (a > 0 && from - a < AROUND && text[a - 1] >= L' ' && text[a - 1] < 0x2000) a--;
    while (b < length && b - to < AROUND && text[b] >= L' ' && text[b] < 0x2000) b++;
    wchar_t *needle = (wchar_t *)calloc((size_t)(b - a) + 1, sizeof(wchar_t));
    BSTR wanted = NULL;
    if (needle) {
        memcpy(needle, text + a, (size_t)(b - a) * sizeof(wchar_t));
        wanted = SysAllocString(needle);
        int earlier = 0;
        for (wchar_t *at = wcsstr(text, needle); at && at < text + a && earlier < 20; at = wcsstr(at + (b - a), needle)) earlier++;
        for (int i = 0; wanted && i <= earlier; i++) {
            if (r) { IUIAutomationTextRange_Release(r); r = NULL; }
            if (FAILED(IUIAutomationTextRange_FindText(all, wanted, FALSE, FALSE, &r)) || !r) { r = NULL; break; }
            if (i < earlier) IUIAutomationTextRange_MoveEndpointByRange(all, TextPatternRangeEndpoint_Start, r, TextPatternRangeEndpoint_End);
        }
    }
    if (r) {
        if (from > a) IUIAutomationTextRange_MoveEndpointByUnit(r, TextPatternRangeEndpoint_Start, TextUnit_Character, steps(a, from), &moved);
        if (b > to) IUIAutomationTextRange_MoveEndpointByUnit(r, TextPatternRangeEndpoint_End, TextUnit_Character, -steps(to, b), &moved);
        if (!says(r, from, to)) { IUIAutomationTextRange_Release(r); r = NULL; }
    }
    SysFreeString(wanted);
    free(needle);
    IUIAutomationTextRange_Release(all);
    return r;
}

/* Where pieces of the text are on the screen. at: first character and the one after the last, for each piece. out: two
 * rectangles for each, as left, top, right and bottom; empty when it is not visible. */
void ew_marks_where(const int64_t *at, size_t n, int64_t *out, size_t room) {
    RECT frame;
    if (!GetWindowRect(GetForegroundWindow(), &frame)) SetRectEmpty(&frame);
    for (size_t i = 0; i + 1 < n && i * 4 + 8 <= room; i += 2) {
        int64_t *to = out + i * 4;
        memset(to, 0, 8 * sizeof *to);
        if (classic) { place_classic(unit_of(at[i]), unit_of(at[i + 1]), &frame, to); continue; }
        IUIAutomationTextRange *r = find(unit_of(at[i]), unit_of(at[i + 1]));
        SAFEARRAY *rects = NULL;
        if (r && SUCCEEDED(IUIAutomationTextRange_GetBoundingRectangles(r, &rects)) && rects) {
            double *d = NULL;
            LONG low = 0, high = -1;
            int used = 0;
            SafeArrayGetLBound(rects, 1, &low);
            SafeArrayGetUBound(rects, 1, &high);
            if (SUCCEEDED(SafeArrayAccessData(rects, (void **)&d))) {
                for (LONG k = 0; k + 3 <= high - low && used < 2; k += 4) {
                    if (!(d[k + 2] > 1) || !(d[k + 3] > 1) || !isfinite(d[k]) || !isfinite(d[k + 1]) || !isfinite(d[k + 2]) || !isfinite(d[k + 3])) continue;
                    RECT whole = {(LONG)round(d[k]), (LONG)round(d[k + 1]), (LONG)round(d[k] + d[k + 2]), (LONG)round(d[k + 1] + d[k + 3])}, seen;
                    if (!IntersectRect(&seen, &whole, &frame) || (!IsRectEmpty(&inside) && !IntersectRect(&seen, &seen, &inside))) continue;
                    if ((seen.bottom - seen.top) * 3 < (whole.bottom - whole.top) * 2) continue; /* Scrolled away. */
                    to[used * 4] = seen.left;
                    to[used * 4 + 1] = seen.top;
                    to[used * 4 + 2] = seen.right;
                    to[used * 4 + 3] = seen.bottom;
                    used++;
                }
                SafeArrayUnaccessData(rects);
            }
        }
        if (rects) SafeArrayDestroy(rects);
        if (r) IUIAutomationTextRange_Release(r);
    }
}

/* Selects a piece of the text, so that typing replaces it. 0 when it is not certain that exactly this is selected now. */
int32_t ew_marks_select(int64_t from, int64_t to) {
    int a = unit_of(from), b = unit_of(to), done = 0;
    if (classic) {
        DWORD x = 0, y = 0;
        DWORD_PTR answer = 0;
        return ew_focus() == classic && tell(EM_SETSEL, (WPARAM)a, (LPARAM)b, &answer) && tell(EM_GETSEL, (WPARAM)&x, (LPARAM)&y, &answer) && x == (DWORD)a && y == (DWORD)b;
    }
    IUIAutomationTextRange *r = find(a, b);
    if (!r) return 0;
    /* An app that has just begun to answer accessibility can lose the first request, so it is asked again. */
    for (int i = 0; i < 50 && !done; i++) {
        if (i % 10 == 0 && FAILED(IUIAutomationTextRange_Select(r))) break;
        ew_pause(30);
        IUIAutomationTextRange *now = selection();
        if (now) { done = says(now, a, b); IUIAutomationTextRange_Release(now); }
    }
    IUIAutomationTextRange_Release(r);
    return done;
}

/* The keys Windows takes for held: 1 Alt, 2 Ctrl, 4 Shift, 8 Windows, 16 Enter. It can miss that one was let go. */
int32_t ew_held_keys(void) {
    const int keys[] = {VK_MENU, VK_CONTROL, VK_SHIFT, VK_LWIN, VK_RETURN};
    int held = 0;
    for (int i = 0; i < 5; i++) if (GetAsyncKeyState(keys[i]) < 0) held |= 1 << i;
    if (GetAsyncKeyState(VK_RWIN) < 0) held |= 8;
    return held;
}

/* Lets go of Alt, Ctrl and Windows. The key that does nothing goes first, or Alt would open a menu and Windows the Start menu. */
void ew_let_go(void) {
    const uint64_t keys[] = {VK_LMENU | 0x38 << 16, VK_RMENU | 0x38 << 16, VK_LCONTROL | 0x1D << 16, VK_RCONTROL | 0x1D << 16, VK_LWIN | 0x5B << 16, VK_RWIN | 0x5C << 16};
    uint64_t send[8] = {0xE8, 0xE8 | (uint64_t)KEYEVENTF_KEYUP << 32};
    size_t n = 2;
    for (int i = 0; i < 6; i++)
        if (GetAsyncKeyState((int)(keys[i] & 0xFFFF)) < 0) send[n++] = keys[i] | (uint64_t)(KEYEVENTF_KEYUP | (i & 1 || i == 4 ? KEYEVENTF_EXTENDEDKEY : 0)) << 32;
    if (n > 2) ew_send(send, n);
}

/* Puts the caret at this place of the text that was read last. */
void ew_marks_caret(int64_t at) {
    IUIAutomationTextRange *r = NULL;
    int to = unit_of(at);
    if (classic) { DWORD_PTR answer = 0; tell(EM_SETSEL, (WPARAM)to, (LPARAM)to, &answer); return; }
    if (!pattern) return;
    if (to >= length) {
        if (FAILED(IUIAutomationTextPattern_get_DocumentRange(pattern, &r)) || !r) return;
        IUIAutomationTextRange_MoveEndpointByRange(r, TextPatternRangeEndpoint_Start, r, TextPatternRangeEndpoint_End);
    } else {
        /* Right after the character before it. */
        int from = to > 0 && IS_LOW_SURROGATE(text[to - 1]) ? to - 2 : to - 1;
        if (from < 0 || !(r = find(from, to))) return;
        IUIAutomationTextRange_MoveEndpointByRange(r, TextPatternRangeEndpoint_Start, r, TextPatternRangeEndpoint_End);
    }
    IUIAutomationTextRange_Select(r);
    IUIAutomationTextRange_Release(r);
}
