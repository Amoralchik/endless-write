# Contributing to Endless Write

Bug reports, typo fixes, language improvements and code are all welcome.

## Report a problem

Open an [issue](https://github.com/Amoralchik/endless-write/issues) and say:

- which app and which text box you typed in,
- what you typed, what you expected, and what happened,
- your Windows version, keyboard layout and language.

For a larger change, open an issue first so we can agree on it before you write the code.

**Never post an API key or private text.** The log in `%LOCALAPPDATA%\EndlessWrite` contains no text you typed, but look
through anything from that folder before you attach it: your own words and settings are stored there too.

## Build

You need 64-bit Windows 10 or 11. There is nothing to install: the C# compiler is part of Windows.

```powershell
.\Build.bat --quiet
```

Without `--quiet` it waits for a key at the end, for people who double-click it.

This makes `EndlessWrite.exe` in the main folder. If the app was running, exit it and start it again to use the new version.

To try a build without touching your own settings and words, give it a separate profile. Exit the running app first.
`--trace` logs timings, never text.

```powershell
.\EndlessWrite.exe --profile "$env:TEMP\endless-write-dev" --trace
```

## Test

Run this before every pull request:

```powershell
.\tests\Run.bat
```

It does not type anything or use your keyboard, and stops at the first failing part. If you changed `src/Packs.cs`, run
`.\tests\Run.bat download` as well, which downloads a real language.

GitHub runs the same tests for every pull request. Its computers have the English spell checker of Windows, but not the
Russian and Ukrainian ones, so a check that needs those has to look for them first.

The engine also asks the Windows spell checker, so results can differ between computers. If a Russian or Ukrainian check
fails before you changed anything, add that language in Windows settings.

| You changed | Add a check to |
|---|---|
| Word suggestions and typo fixes | `tests/typos.txt`, `tests/EngineTests.cs` |
| Commas and sentence ends | `tests/PunctuationTests.cs` |
| Following the text before the caret | `tests/TypingTests.cs` |
| Which keys take a word | `tests/KeyTests.cs` |
| Noticing full-screen games and similar programs | `tests/KeyTests.cs` |
| Shortcuts | `tests/ShortcutsTests.cs` |
| Mixed-up words | `tests/MixupsTests.cs` |
| Next words and the word before | `tests/PairsTests.cs` |
| Learning the user's own phrases | `tests/PhrasesTests.cs` |
| The local model | `tests/PredictorTests.cs` (add `MODEL_FOLDER` to try a real one) |
| Models for rewriting on this computer, and choosing models | `tests/LocalModelsTests.cs` (add `MODEL_FILE` to rewrite with a real one) |
| Text typed on the wrong layout | `tests/SlipTests.cs` |
| Reading keyboard layouts | `tests/LayoutTests.cs` |
| Practising typos | `tests/PracticeTests.cs` |
| Backup and restore | `tests/BackupTests.cs` |
| The settings window | `tests/SettingsTests.cs` |
| Fixing a whole message | `tests/ProofreaderTests.cs`, and `tests/CheckerTests.cs` for its window |
| AI rewriting | `tests/AiTests.cs` (uses a pretend service, so no key is needed) |

`tests/HeldOut.cs` measures accuracy on random typing mistakes. Compare its numbers before and after a change to how
words are ranked, so that the engine is not just tuned to `typos.txt`. The number is the mistakes per word, then the language:

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo -codepage:65001 -optimize -out:HeldOut.exe src\Speller.cs src\Typos.cs src\Vocabulary.cs src\Engine.cs src\Phrases.cs src\Packs.cs src\Pairs.cs tests\HeldOut.cs
```

```powershell
.\HeldOut.exe data 1 en
```

`tests/e2e` types into real windows. It is not part of `Run.bat`, and you must leave the keyboard and mouse alone while it
runs. `Driver.cs` needs the app running. Its arguments are `box FOLDER` for plain Windows text boxes, or
`chrome FOLDER editor.html` for Chrome, where `FOLDER` is an existing folder for its files. Windows learns the test typos,
so run `Forget.cs` with `snapshot FILE` before it and `clean FILE` after it.

## Code

The table under *For developers* in the [README](README.md#for-developers) says what each source file does.

- Use C# 5 only. The compiler in Windows does not know newer syntax such as `$"..."`, `?.`, `nameof` or `=>` members.
- Do not add packages or other dependencies. The app must build with `Build.bat` alone.
- New `.cs` files in `src` are compiled automatically. A new `.xaml` file must be added to `Build.bat`, and to
  `tests/Run.bat` if a test needs it.
- Save files as UTF-8.
- Update the README when something changes for the user, and add a line to `CHANGELOG.md`, which the app shows on its last settings page.
  A new version also needs its number in `src/App.cs` and `src/app.manifest`; the tests check that all three agree.

### Promises to keep

- **Typed text stays private.** Never write it to the log or to disk, apart from the words the user added or picked,
  the typos they corrected themselves, single words they brought back after a fix, and the shortcuts they made.
  Phrases are the one exception: only after the user switched them on, only two or three neighbouring words at a time,
  encrypted, never from a password box or a blocked app, and never in a backup.
- **Offline by default.** The internet is used only when the user downloads a language or its next words, checks for updates, or uses AI rewriting. Text is sent
  only after they press Rewrite.
- **Password boxes are ignored.**
- **Typing never waits.** Keep slow work out of the key handling in `src/Keyboard.cs`.
- **A missing fix is better than a wrong one.** Apply a change without asking only when it is clear-cut, and let
  **Backspace** undo it.

## Word lists

- **A typo is not fixed, or is taken for a real word:** add it to `data/en.fix.txt` as `typed meant`, one per line.
  Russian and Ukrainian have `data/ru.fix.txt` and `data/uk.fix.txt`. Leave out anything that is a real word in some sentence,
  because these fixes are applied without asking when automatic fixes are on.
- **A test case for a typo:** add it to `tests/typos.txt` in the same format. The same word twice means it is correct.
- **A word is missing or should not be there:** `data/en.txt`, `ru.txt` and `uk.txt` are made by `tests/BuildVocabulary.cs`
  from the `_50k` files. Change the rules there rather than the result, or your change is lost at the next rebuild.
- Leave the `_50k` files as they are.
- **Ukrainian words with an apostrophe:** `uk_50k.txt` has none, because it was cut at each apostrophe (`п'ять` became `п` and `ять`).
  `BuildVocabulary.cs` joins the halves again and estimates how common each word is. The estimates are rough. A word in
  `uk.fix.txt` counts as common, so adding `любовю любов'ю` there and rebuilding also corrects its rank.

Before you commit a rebuilt list, check it for personal words. Windows adds words you type often to its dictionary, and
the rebuild uses that dictionary.

## Pull requests

1. Fork the repository and make a branch from `main`.
2. Keep each pull request to one change, with its tests.
3. Start the commit message with a short line saying what the change does, such as `Suggest missing commas`.
4. Say what you tested, and in which apps if it affects typing.

## Release

1. Put the new version in `src/App.cs`, `src/app.manifest` and `CHANGELOG.md`, and merge that.
2. Tag that commit on `main` and push the tag, for example `git tag v1.3` and `git push origin v1.3`.
3. GitHub builds and tests it, signs a record of the build, and makes a draft release. Edit its notes and publish it.

Do not replace the zip with one built on your own computer: the README promises that it comes from GitHub, and the check
described there would fail.

## Licence

By contributing you agree that your code is shared under the MIT licence (`LICENSE`), and changes to the word lists taken
from FrequencyWords under CC BY-SA 4.0 (`data/ATTRIBUTION.md`).
