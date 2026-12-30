#pragma once
#include <windows.h>
#include <stddef.h>
#include <stdint.h>

/* UTF-8 to UTF-16, ended by a zero. Free it with free(). */
wchar_t *ew_wide(const uint8_t *s, size_t n);
/* UTF-16 to UTF-8. Returns the bytes it takes, and writes them only if they fit. Length -1: up to the zero. */
int64_t ew_give(const wchar_t *s, int length, uint8_t *out, size_t room);
/* What a key press types on a layout, without disturbing dead keys. Returns the number of characters. */
int ew_read_key(UINT vk, UINT scan, BYTE *state, HKL layout, wchar_t *text, int room);
/* Marks a label as text that screen readers read out when it changes. */
void ew_live_region(HWND label);
/* The tile of the app, grey while it rests. */
HICON ew_icon(int size, int on);
/* The window with the keyboard. */
HWND ew_focus(void);
/* Accessibility, for the thread that asks. */
struct IUIAutomation *ew_automation(void);
/* Waits, but answers other programs that ask for something. */
void ew_pause(int32_t milliseconds);
/* Sends key presses, each as vk | scan << 16 | flags << 32. */
void ew_send(const uint64_t *keys, size_t n);
/* Whether a full-screen game is in front. */
int32_t ew_game(void);
