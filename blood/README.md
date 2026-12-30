# Endless Write in Blood

The same app as in `src/`, written in [Blood](https://github.com/anomalyco/blood) 0.0.23. An experiment next to the C#
version, which stays the one to use every day: Blood is a pre-alpha language.

It keeps its own files in `%LOCALAPPDATA%\EndlessWriteBlood`, so neither version changes anything of the other. Only one
of them can take the keys: if the C# one is running, this one starts switched off.

## Build

Run `./Build.sh` in Git Bash. It needs `blood` on the PATH, Clang in `BLOOD_CC` and the Windows SDK. The word lists come
from `../data`.

## Release

`./Pack.sh` builds the exe and makes `EndlessWrite-1.6-blood.zip`, with the number from `window.blood`. Tag it
`v1.6-blood` and publish it as a pre-release: the C# version looks for updates at the latest full release and would not
understand this number. This version only looks at the releases whose tags end in `-blood`.

## How it is put together

- `app/native/*.c` is the part of Windows that Blood cannot reach: the keyboard hook, the suggestion strip, the tray icon,
  accessibility, the spell checker, the clipboard and HTTPS. It decides nothing.
- `desk.blood` decides what a key press does, without touching Windows, so tests can play it through.
- `marks.blood` underlines mistakes in the text box, on a thread of its own. `native/marks.c` reads the text and finds the
  words on the screen, `native/desk.c` draws the lines and the card, and `grammar.blood` says what counts as a mistake.
- `advisor.blood` and `engine.blood` find the suggestions, on a thread of their own.
- `ghost.blood` decides what autocomplete asks the model and how much of the answer to show.
- `window.blood` and `pages.blood` are the settings, `helper.blood` is the window that fixes or rewrites a text. Each is the
  same program started once more, so a problem there never stops the typing.
- `vendor/` holds Blood's own `ui`, `regex` and `abi` packages. Changes to them say "Endless Write patch".

## Tests

`blood test app/desk_tests.blood`, and the same for `ghost_tests`, `grammar_tests`, `settings_tests`, `text_work_tests` and `model_tests`.
`probe.blood`, `probe_rules.blood`, `probe_text.blood` and `probe_model.blood` write down answers to compare with those of the C# version.

## Mistakes in what you wrote

The rules of Fix my message answer at once: spelling, commas, mixed-up words, text on the wrong layout. For grammar, the
model file chosen for rewriting corrects each line after a pause of about a second, and `grammar.blood` compares both. It
keeps only what looks like a correction, not new wording. Nothing is asked when rewriting uses a service on the internet.

The whole text of the box is read for this, up to 10,000 characters. It stays in memory, goes nowhere but to the model on
this computer, and is forgotten when another text box gets the keyboard. Password boxes, address bars and apps where
suggestions are off are not read.

## Autocomplete

Off until it is switched on, because it needs a model for the next words. After a pause of 60 ms, the model goes on from the last
whole word, and a grammar makes it start with the letters typed since. An answer on its way is kept while the user types just
what it says, and its words show one by one, as soon as each is sure. `ghost.blood` shows only the words the model is sure
enough of, up to the end of the sentence, and nothing when it is not sure of any. In a try with 30 everyday beginnings, both
small models had something for most English ones and for few in Ukrainian or Russian.

The grey text appears only at the end of a line, in apps that say exactly where the caret is. A correction on the strip goes
first when the same key takes both: then there is no grey text, and Tab takes the correction. A word that is only half typed
does not count as a mistake here. When an app has no place for the grey text, the log says so once, with the app and a number
for the reason (see `place_ghost` in `advisor.blood` and `ew_after_caret` in `native/field.c`). It runs in a second place (`-np 2`) of the same llama.cpp,
so that the words on the strip do not have to wait for it.

The model gets up to 200 characters before the caret, and only from text boxes where suggestions are on.

## Models on this computer

`predictor.blood` runs llama.cpp, a separate program, and asks it which words fit the sentence so far; the engine only lets
it change the order of the words it already found. `host.blood` runs a larger model file for rewriting, in a program of its
own without a window, because the rewriting window closes after each text. It closes the model after five minutes without
work. `models.blood` lists the models and downloads them.

The page AI models has one list for both jobs, and any model file can do either. Our own come first:
[Endless 2B](https://huggingface.co/Amoralchik/endless-2b) for rewriting and grammar, and
[Endless 0.8B](https://huggingface.co/Amoralchik/endless-0.8b) for the next words. A large model may be too slow for the next
words, which only use the processor, and one without a chat template follows instructions badly; the page says so. Models of
Ollama, LM Studio and services on the internet can only rewrite, because the next words need the chances of each word, and
nothing that is being typed may leave this computer.

The rewritten text, the instruction of a style and the API key are typed into text boxes of Windows (`native/box.c`),
because Blood's own have one line and cannot hide a key.

## Different from the C# version

- Mistakes are underlined in the text box while you write, with a card that says what is wrong.
- Autocomplete shows the rest of the sentence in grey after the caret.
- Fix my message lists the places below the text. In the C# version, the words in the text can be clicked.
- There are no tooltips, so the instruction of an own style is not shown when the mouse is over its button.
- The settings can be searched (Ctrl K).
