# Endless Write in Blood

The same app as in `src/`, written in [Blood](https://github.com/anomalyco/blood) 0.0.23. An experiment next to the C#
version, which stays the one to use every day: Blood is a pre-alpha language.

It keeps its own files in `%LOCALAPPDATA%\EndlessWriteBlood`, so neither version changes anything of the other. Only one
of them can take the keys: if the C# one is running, this one starts switched off.

## Build

Run `./Build.sh` in Git Bash. It needs `blood` on the PATH, Clang in `BLOOD_CC` and the Windows SDK. The word lists come
from `../data`.

## Release

`./Pack.sh` builds the exe and makes `EndlessWrite-1.5.1-blood.zip`, with the number from `window.blood`. Tag it
`v1.5.1-blood` and publish it as a pre-release: the C# version looks for updates at the latest full release and would not
understand this number. This version only looks at the releases whose tags end in `-blood`.

## How it is put together

- `app/native/*.c` is the part of Windows that Blood cannot reach: the keyboard hook, the suggestion strip, the tray icon,
  accessibility, the spell checker, the clipboard and HTTPS. It decides nothing.
- `desk.blood` decides what a key press does, without touching Windows, so tests can play it through.
- `advisor.blood` and `engine.blood` find the suggestions, on a thread of their own.
- `window.blood` and `pages.blood` are the settings, `helper.blood` is the window that fixes or rewrites a text. Each is the
  same program started once more, so a problem there never stops the typing.
- `vendor/` holds Blood's own `ui`, `regex` and `abi` packages. Changes to them say "Endless Write patch".

## Tests

`blood test app/desk_tests.blood`, and the same for `settings_tests`, `text_work_tests` and `model_tests`.
`probe.blood`, `probe_rules.blood`, `probe_text.blood` and `probe_model.blood` write down answers to compare with those of the C# version.

## Models on this computer

`predictor.blood` runs llama.cpp, a separate program, and asks it which words fit the sentence so far; the engine only lets
it change the order of the words it already found. `host.blood` runs a larger model file for rewriting, in a program of its
own without a window, because the rewriting window closes after each text. It closes the model after five minutes without
work. `models.blood` lists the models and downloads them.

The rewritten text, the instruction of a style and the API key are typed into text boxes of Windows (`native/box.c`),
because Blood's own have one line and cannot hide a key.

## Different from the C# version

- Fix my message lists the places below the text. In the C# version, the words in the text can be clicked.
- There are no tooltips, so the instruction of an own style is not shown when the mouse is over its button.
- The settings can be searched (Ctrl K).
