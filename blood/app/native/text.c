/* The Windows spell checker and encryption for the user's account. Text is UTF-8 on the Blood side. */
#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#include "ew.h"
#include <objbase.h>
#include <spellcheck.h>
#include <wincrypt.h>
#include <stdlib.h>
#include <string.h>
#include <wctype.h>

/* The SDK library that has these two is not linked, so they are written out. */
static const CLSID SPELL_FACTORY = {0x7ab36653, 0x1796, 0x484b, {0xbd, 0xfa, 0xe7, 0x4f, 0x1d, 0xb7, 0xc1, 0xdc}};
static const IID SPELL_FACTORY_IID = {0x8e018a9d, 0x2415, 0x4677, {0xbf, 0x08, 0x79, 0x4e, 0xa6, 0x1f, 0x94, 0xbb}};

/* ---- Text ---------------------------------------------------------------------------------- */

wchar_t *ew_wide(const uint8_t *s, size_t n) {
    int w = n ? MultiByteToWideChar(CP_UTF8, 0, (const char *)s, (int)n, NULL, 0) : 0;
    wchar_t *out = (wchar_t *)malloc(((size_t)w + 1) * sizeof(wchar_t));
    if (!out) return NULL;
    if (w) MultiByteToWideChar(CP_UTF8, 0, (const char *)s, (int)n, out, w);
    out[w] = 0;
    return out;
}

int64_t ew_give(const wchar_t *s, int length, uint8_t *out, size_t room) {
    if (length < 0) length = (int)wcslen(s);
    if (!length) return 0;
    int n = WideCharToMultiByte(CP_UTF8, 0, s, length, NULL, 0, NULL, NULL);
    if ((size_t)n <= room) WideCharToMultiByte(CP_UTF8, 0, s, length, (char *)out, n, NULL, NULL);
    return n;
}

/* ---- Spell checker --------------------------------------------------------------------------- */

typedef struct {
    ISpellChecker *checker;
    wchar_t tag[32];
    wchar_t **learned;
    size_t count;
    FILETIME seen;
} Speller;

static Speller spellers[64];
static int speller_count;
static SRWLOCK spell_lock = SRWLOCK_INIT;

/* Every thread that uses COM joins the shared apartment. Doing that again is harmless. */
static void com(void) {
    static __declspec(thread) int ready;
    if (!ready) { CoInitializeEx(NULL, COINIT_MULTITHREADED); ready = 1; }
}

int32_t ew_spell_open(const uint8_t *tag, size_t n) {
    com();
    wchar_t *name = ew_wide(tag, n);
    if (!name) return 0;
    int32_t found = 0;
    AcquireSRWLockExclusive(&spell_lock);
    for (int i = 0; i < speller_count && !found; i++) if (!_wcsicmp(spellers[i].tag, name)) found = i + 1;
    ISpellCheckerFactory *factory = NULL;
    if (!found && speller_count < 64 && wcslen(name) < 32 &&
        SUCCEEDED(CoCreateInstance(&SPELL_FACTORY, NULL, CLSCTX_INPROC_SERVER, &SPELL_FACTORY_IID, (void **)&factory))) {
        BOOL yes = FALSE;
        ISpellChecker *checker = NULL;
        if (SUCCEEDED(ISpellCheckerFactory_IsSupported(factory, name, &yes)) && yes &&
            SUCCEEDED(ISpellCheckerFactory_CreateSpellChecker(factory, name, &checker))) {
            Speller *s = &spellers[speller_count++];
            s->checker = checker;
            wcscpy(s->tag, name);
            found = speller_count;
        }
        ISpellCheckerFactory_Release(factory);
    }
    ReleaseSRWLockExclusive(&spell_lock);
    free(name);
    return found;
}

static Speller *speller(int32_t id) { return id > 0 && id <= speller_count ? &spellers[id - 1] : NULL; }

int32_t ew_spell_correct(int32_t id, const uint8_t *word, size_t n) {
    com();
    Speller *s = speller(id);
    wchar_t *text = s ? ew_wide(word, n) : NULL;
    if (!text) return 0;
    int32_t correct = 1;
    IEnumSpellingError *errors = NULL;
    if (SUCCEEDED(ISpellChecker_Check(s->checker, text, &errors)) && errors) {
        ISpellingError *error = NULL;
        if (IEnumSpellingError_Next(errors, &error) == S_OK && error) { correct = 0; ISpellingError_Release(error); }
        IEnumSpellingError_Release(errors);
    }
    free(text);
    return correct;
}

int64_t ew_spell_suggest(int32_t id, const uint8_t *word, size_t n, int32_t limit, uint8_t *out, size_t room) {
    com();
    Speller *s = speller(id);
    wchar_t *text = s ? ew_wide(word, n) : NULL;
    if (!text) return 0;
    int64_t used = 0;
    IEnumString *items = NULL;
    if (SUCCEEDED(ISpellChecker_Suggest(s->checker, text, &items)) && items) {
        LPOLESTR item = NULL;
        for (int32_t i = 0; i < limit && IEnumString_Next(items, 1, &item, NULL) == S_OK; i++) {
            size_t left = (size_t)used < room ? room - (size_t)used : 0;
            int64_t more = ew_give(item, -1, out + (left ? used : 0), left);
            used += more;
            if ((size_t)used < room) out[used] = '\n';
            used++;
            CoTaskMemFree(item);
        }
        IEnumString_Release(items);
    }
    free(text);
    return used;
}

static void read_learned(Speller *s, const wchar_t *path) {
    HANDLE file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
    if (file == INVALID_HANDLE_VALUE) return;
    DWORD size = GetFileSize(file, NULL), got = 0;
    wchar_t *text = size < 16 * 1024 * 1024 ? (wchar_t *)malloc(size + sizeof(wchar_t)) : NULL;
    if (text && ReadFile(file, text, size, &got, NULL)) {
        text[got / sizeof(wchar_t)] = 0;
        wchar_t *next = NULL;
        for (wchar_t *line = wcstok(text[0] == 0xFEFF ? text + 1 : text, L"\r\n", &next); line; line = wcstok(NULL, L"\r\n", &next)) {
            wchar_t **more = (wchar_t **)realloc(s->learned, (s->count + 1) * sizeof(wchar_t *));
            if (!more) break;
            s->learned = more;
            if ((s->learned[s->count] = _wcsdup(line)) != NULL) s->count++;
        }
    }
    free(text);
    CloseHandle(file);
}

int32_t ew_spell_learned(int32_t id, const uint8_t *word, size_t n) {
    Speller *s = speller(id);
    if (!s) return 0;
    /* Windows keeps one list for the region ("ru-RU") and one for the language ("ru"). */
    wchar_t root[MAX_PATH], region[MAX_PATH + 64], general[MAX_PATH + 64];
    DWORD length = GetEnvironmentVariableW(L"APPDATA", root, MAX_PATH);
    if (!length || length >= MAX_PATH) return 0;
    wsprintfW(region, L"%s\\Microsoft\\Spelling\\%s\\default.dic", root, s->tag);
    wsprintfW(general, L"%s\\Microsoft\\Spelling\\%.2s\\default.dic", root, s->tag);
    WIN32_FILE_ATTRIBUTE_DATA a = {0}, b = {0};
    if (!GetFileAttributesExW(region, GetFileExInfoStandard, &a)) memset(&a, 0, sizeof a);
    if (!GetFileAttributesExW(general, GetFileExInfoStandard, &b)) memset(&b, 0, sizeof b);
    FILETIME latest = CompareFileTime(&b.ftLastWriteTime, &a.ftLastWriteTime) > 0 ? b.ftLastWriteTime : a.ftLastWriteTime;
    wchar_t *text = ew_wide(word, n);
    if (!text) return 0;
    AcquireSRWLockExclusive(&spell_lock);
    if (CompareFileTime(&latest, &s->seen)) {
        for (size_t i = 0; i < s->count; i++) free(s->learned[i]);
        s->count = 0;
        read_learned(s, region);
        read_learned(s, general);
        s->seen = latest;
    }
    int32_t found = 0;
    for (size_t i = 0; i < s->count && !found; i++) found = CompareStringOrdinal(s->learned[i], -1, text, -1, TRUE) == CSTR_EQUAL;
    ReleaseSRWLockExclusive(&spell_lock);
    free(text);
    return found;
}

/* ---- Encryption ------------------------------------------------------------------------------ */

static int64_t crypt(int hide, const uint8_t *data, size_t n, uint8_t *out, size_t room) {
    DATA_BLOB in = {(DWORD)n, (BYTE *)data}, done = {0, NULL};
    BOOL ok = hide ? CryptProtectData(&in, NULL, NULL, NULL, NULL, CRYPTPROTECT_UI_FORBIDDEN, &done)
                   : CryptUnprotectData(&in, NULL, NULL, NULL, NULL, CRYPTPROTECT_UI_FORBIDDEN, &done);
    if (!ok) return -1;
    if (done.cbData <= room) memcpy(out, done.pbData, done.cbData);
    SecureZeroMemory(done.pbData, done.cbData);
    LocalFree(done.pbData);
    return done.cbData;
}

int64_t ew_protect(const uint8_t *data, size_t n, uint8_t *out, size_t room) { return crypt(1, data, n, out, room); }
int64_t ew_unprotect(const uint8_t *data, size_t n, uint8_t *out, size_t room) { return crypt(0, data, n, out, room); }

/* ---- Keyboard layouts -------------------------------------------------------------------------- */

int32_t ew_layouts(int64_t *out, size_t room) {
    HKL all[32];
    int n = GetKeyboardLayoutList(32, all);
    if (n > (int)room) n = (int)room;
    for (int i = 0; i < n; i++) out[i] = (int64_t)(intptr_t)all[i];
    return n;
}

int64_t ew_layout_language(int64_t layout, uint8_t *out, size_t room) {
    wchar_t name[LOCALE_NAME_MAX_LENGTH] = L"";
    if (!LCIDToLocaleName(MAKELCID((WORD)(layout & 0xFFFF), SORT_DEFAULT), name, LOCALE_NAME_MAX_LENGTH, 0)) return ew_give(L"en", -1, out, room);
    if (!wcscmp(name, L"pt-BR")) return ew_give(L"pt_br", -1, out, room);
    wchar_t *dash = wcschr(name, L'-');
    if (dash) *dash = 0;
    if (!wcscmp(name, L"nb") || !wcscmp(name, L"nn")) wcscpy(name, L"no");
    return ew_give(name, -1, out, room);
}

int ew_read_key(UINT vk, UINT scan, BYTE *state, HKL layout, wchar_t *text, int room) {
    /* Flag 4 leaves the app's own dead-key state untouched. */
    int n = ToUnicodeEx(vk, scan, state, text, room, 4, layout);
    return n <= 0 || iswcntrl(text[0]) ? 0 : n;
}

uint32_t ew_layout_character(int64_t layout, uint32_t scan, uint32_t shift) {
    HKL handle = (HKL)(intptr_t)layout;
    UINT vk = MapVirtualKeyExW(scan, MAPVK_VSC_TO_VK, handle);
    BYTE state[256] = {0};
    wchar_t text[8];
    if (shift) state[VK_SHIFT] = 0x80;
    return vk && ew_read_key(vk, scan, state, handle, text, 8) == 1 ? text[0] : 0;
}
