# Endless Write

Phone-style word suggestions and typo fixes for Windows, in any text box, including apps where the
Windows suggestions do not work, such as Discord. It runs offline.

## Start

Download the zip from [Releases](https://github.com/Amoralchik/endless-write/releases/latest) and unpack all of it into a
folder that will stay there. It needs 64-bit Windows 10 or 11 and nothing else. Windows may warn that the publisher is
unknown, because the app is not signed. To build it yourself instead, download the source and double-click `Build.bat`.

Double-click **`EndlessWrite.exe`**. A blue icon appears near the clock. Click it for the settings, or right-click it
to pause, or to turn suggestions on or off for the app you last typed in. Starting it a second time also opens the settings.

## Use

Just type. A small strip of suggestions appears above the caret, or below it while Windows' own suggestions are
also switched on. To see only one strip, right-click the icon and choose **Windows suggestions are on too**.

| Key | What it does |
|---|---|
| **Tab** (can be changed) | Take the highlighted word |
| **Up**, then **Left / Right**, **Enter** | Choose another word |
| **Left / Right** without **Up** | The same, if switched on in Settings, Typing |
| **Esc** | Hide the strip for this word |
| Mouse click | Take that word |
| **Ctrl+Alt+O** | Turn everything on or off |

- Misspelled beginnings work too: `definat` suggests *definitely*.
- Already pressed space? The fix is still offered, and **Tab** replaces the word behind you.
- A space is added after a word you take. Typing `,` or `.` next removes it, and an extra space is ignored.
- Missing commas are suggested too: `думаю что` offers *думаю, что*, and `tried but i` offers *tried, but i*.
- Two spaces end the sentence: `how are you` becomes *how are you?*, others get a full stop. **Backspace** brings the spaces back.
- For a word it does not know, choose **Add "word"** at the end of the strip to keep it.

## Settings

**Typing**: which key takes the highlighted word (Tab, Enter, Tab or Enter, Right arrow, Ctrl+Space, or only after Up),
automatic fixes on space (clear-cut commas included), punctuation, the space after a chosen word, and starting with Windows.
Enter takes a word only when it looks unfinished or misspelled, so on a finished word it still sends your message.
With automatic fixes, **Backspace** right after a fix brings your text back, and that word is left alone until a restart.

**Languages**: English, Russian and Ukrainian are included. 28 more can be downloaded. The language is recognised from
the letters and the keyboard layout, and languages in the Latin alphabet can be mixed freely. Typo fixes are best when the
language is also added in Windows, because its spell checker is used too.

**My words**: find, add, edit and delete your own words. Words you take from the suggestions are added by themselves.

Suggestions are off at first in terminals, code editors and password managers.

Windows adds words you type often to your personal dictionary, typos included. Endless Write knows this and still
offers a fix when such a word is one slip away from a common one.

## Privacy

The app sees key presses, because that is how it knows the current word. It keeps the last 200 characters in memory only,
and forgets them when you press Enter, click, or change windows. It uses the internet only when you press Download in Languages, to fetch that word list from GitHub. Password boxes are ignored.
Saved in `%LOCALAPPDATA%\EndlessWrite`: your settings, the words you added or picked, downloaded languages, and a small log that never contains text.

## Limits

- Apps running as administrator are invisible to it, unless you run it as administrator too.
- Apps that tell Windows nothing about their text box (some games) get no suggestions.
- In forms, Tab takes the suggestion while the strip is visible. Press Esc first to move to the next field.

## For developers

`Build.bat` builds with the C# compiler that is part of Windows. `tests\Run.bat` runs all tests that leave the keyboard alone; `tests\Run.bat download` also tries a real language download.
`tests\e2e` types into real windows and must not be disturbed while it runs; use `Forget.cs` around it, because
Windows learns the test typos. `--profile FOLDER --trace` logs timings, never text.

| File | Job |
|---|---|
| `src/Keyboard.cs` | Watches keys, types replacements |
| `src/Typing.cs` | Follows the text before the caret |
| `src/TextField.cs` | Reads the caret position and text box type from Windows |
| `src/Advisor.cs` | Turns each key press into an offer |
| `src/Engine.cs`, `Vocabulary.cs`, `Typos.cs`, `Speller.cs` | Find and rank words |
| `src/Punctuation.cs` | Commas and sentence ends |
| `src/Packs.cs` | Downloads and cleans languages |
| `src/SettingsWindow.xaml`, `SettingsWindow.cs` | The settings window |
| `src/Popup.cs`, `App.cs`, `Settings.cs` | The strip, the menu, the options |

## Credits

Word lists: [FrequencyWords](https://github.com/hermitdave/FrequencyWords) by Hermit Dave, CC BY-SA 4.0. See `data/ATTRIBUTION.md`.

## Licence

The code is MIT (`LICENSE`). The word lists in `data` are CC BY-SA 4.0 (`data/ATTRIBUTION.md`).
