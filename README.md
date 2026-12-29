# Endless Write

![Endless Write: a strip of suggestions for a misspelled word, an underlined mistake with its correction, and the rest of a sentence in grey](docs/banner.png)

Phone-style word suggestions and typo fixes for Windows, in any text box, including apps where the
Windows suggestions do not work, such as Discord. It runs offline. If you like, AI can also rewrite what you wrote.

## Two versions

| | **1.5** | **1.6-blood** |
|---|---|---|
| For | Every day | Trying out what is new |
| Look | The older one | The one in the pictures on this page |
| Only here | Clickable words in Fix my message, tooltips | [Underlined mistakes](#mistakes-underlined), [autocomplete](#autocomplete), [our own AI models](#our-own-models), search in the settings |
| Written in | C#, in `src` | [Blood](https://github.com/anomalyco/blood), a very young language, in [`blood`](blood/README.md) |
| Download | [Latest release](https://github.com/Amoralchik/endless-write/releases/latest) | The pre-releases ending in `-blood` on [Releases](https://github.com/Amoralchik/endless-write/releases) |

Everything below is about both, unless it says otherwise. They keep separate settings and words, and only one of them can take the keys at a time.

## Start

Download the zip from [Releases](https://github.com/Amoralchik/endless-write/releases/latest) and unpack all of it into a
folder that will stay there. It needs 64-bit Windows 10 or 11 and nothing else. Windows may warn you about it:
[why, and what you can do](#can-i-trust-it).

Double-click **`EndlessWrite.exe`**, or `EndlessWriteBlood.exe` in the Blood version. An icon with two lines and a violet caret <img src="docs/logo.svg" width="16" height="16" alt=""> appears near the clock (blue-violet in the versions released so far). Click it for the settings, or right-click it
to pause, or to turn suggestions on or off for the app you last typed in. Starting it a second time also opens the settings.

## Can I trust it?

A program that sees your key presses should have to answer that. [Privacy](#privacy) says what happens to them. You do not
have to take its word for it:

**Build it yourself.** This takes a minute and installs nothing, because the compiler is already part of Windows.

1. Download the [source as a zip](https://github.com/Amoralchik/endless-write/archive/refs/heads/main.zip).
2. Right-click the zip, choose **Properties**, tick **Unblock** if it is there, and press **OK**. Windows marks files from the
   internet, and this removes the mark from the zip you chose to open.
3. Right-click it again, choose **Extract All**, and pick a folder that will stay there.
4. Open that folder and double-click `Build.bat`. When it says *Built EndlessWrite.exe*, double-click `EndlessWrite.exe` next to it.

`Build.bat` is a short text file: right-click it and choose **Edit** to read it first.

**Or check the download.** Releases after 1.2 are built by GitHub from the source here, not on the author's computer, and
GitHub signs a record of it. With the [GitHub command line](https://cli.github.com) you can check that a zip is that one:

```powershell
gh attestation verify EndlessWrite-1.3.zip --repo Amoralchik/endless-write
```

This proves which source the zip was made from. It does not say that the source is good; for that, read it or ask someone who can.
The `-blood` pre-releases are built on the author's computer and have no such record; to build that version yourself, see [its own page](blood/README.md#build).

In the C# version, key presses arrive in `src/Keyboard.cs`, and only `src/Packs.cs`, `src/Updates.cs`, `src/Ai.cs` and, to download models, `src/Llama.cs` connect to the internet.

**About the blue window, "Windows protected your PC".** Windows shows it for programs that are not signed and that few people have
downloaded yet. It does not mean that something bad was found. If you are happy with where your copy came from, choose **More info**, then
**Run anyway**. If you are not, build it yourself. If Smart App Control is on in Windows 11, it may block the app with no such
choice. Do not switch it off just for this app.

## Use

<img src="docs/typing.png" width="700" alt="The Typing page of the settings in the dark look, with a preview of the suggestions for a misspelled word">

Just type. A small strip of suggestions appears above the caret, or below it while Windows' own suggestions are
also switched on. To see only one strip, right-click the icon and choose **Windows suggestions are on too**.

Other programs that suggest, fix or replace words can clash with this one, because both may change the same word. The app tells you
once when it sees Lightkey, Punto Switcher, Grammarly, LanguageTool, PhraseExpress, Espanso or Beeftext running. While one is, the menu
of the icon and **Settings, Typing** say so, with what to do about it. The app never closes or changes them.

| Key | What it does |
|---|---|
| **Tab** (can be changed) | Take the highlighted word |
| **Alt+1**, **Alt+2**, **Alt+3** | Take the first, second or third word directly (the digits above the letters, not the number pad) |
| **Up**, then **Left / Right**, **Enter** | Choose another word |
| **Left / Right** without **Up** | The same, if switched on in Settings, Typing |
| **Esc** | Hide the strip for this word |
| Mouse click | Take that word |
| **Ctrl+Alt+O** (can be changed) | Turn suggestions on or off, like the switch at the bottom left of the settings |
| **Ctrl+Alt+F** (can be changed) | Fix the whole message, see [below](#fix-a-whole-message) |
| **Ctrl+Alt+I** (can be changed) | Rewrite text with AI, once it is set up |

- Misspelled beginnings work too: `definat` suggests *definitely*.
- It can look at the word before: after *good*, `mo` offers *morning*. After a space it suggests the next word. For this, press **Add next words** for your languages in Settings, Languages.
- It can learn your phrases: type `see you at the Hormuz office` once, and `see you at the` offers *Hormuz* first. This is off until you switch on **Learn my own phrases** in Settings, Typing.
- Ukrainian apostrophes: `памятаю` offers *пам'ятаю*. One switch puts them in by itself when you press space: open Settings, Languages, and press the gear next to Ukrainian.
- It learns your typos: once you correct one from the strip or with Fix my message, the same word comes first next time. After three times it also
  counts as an obvious mistake, for automatic fixes if you switched them on.
- Wrong keyboard layout? `ghbdtn` offers *привет*, and `руддщ` offers *hello*. The strip says so, and taking the word also
  switches the layout. A few words in a row are fixed together.
- Already pressed space? The fix is still offered, and **Tab** replaces the word behind you.
- A space is added after a word you take. Typing `,` or `.` next removes it, and an extra space is ignored.
- Missing commas are suggested too: `думаю что` offers *думаю, что*, and `tried but i` offers *tried, but i*.
- Mixed-up words are noticed in clear cases: `your going` offers *you're going*, `better then me` offers *better than me*, and
  `хочу учится` offers *хочу учиться*. They are never changed without asking.
- Two spaces end the sentence: `how are you` becomes *how are you?*, others get a full stop. **Backspace** brings the spaces back.
- Shortcuts for texts you type often: in Settings, Shortcuts, let `addr` stand for your address or `omw` for *on my way*.
  The text then comes first on the strip whenever you type the short word.
- For a word it does not know, choose **Add "word"** at the end of the strip to keep it.
- It stops marking and correcting an unknown word, such as a name, once you have typed it three times and left it as it is. Obvious mistakes and typos you corrected before are still
  fixed. This is remembered only until the app closes; **Add "word"** keeps it for good.

## Mistakes, underlined

*In 1.6-blood.* Mistakes in what you wrote get a red line, right in the text box. Point at one to see what is wrong, such as *Wrong verb form*, and click the right word to put it in.

Spelling, commas, mixed-up words and the wrong keyboard layout are checked at once. Grammar is checked too when a model on this computer does the rewriting, after a pause of about a second.
Both have a switch in Settings, Typing.

## Autocomplete

*In 1.6-blood.* While you type, the rest of the sentence can appear in grey after the text cursor. **Tab** takes it, **Esc** sends it away, and typing on ignores it.
It shows only words the model is fairly sure of, and only at the end of a line, in apps that say exactly where the cursor is.

It is off until you switch it on in Settings, Typing, and it needs a [model for next words](#our-own-models). It works best in English.

## Fix a whole message

Typed fast and only looked up at the end? Press **Ctrl+Alt+F** before you send. It checks the selected text, or everything in the
box when nothing is selected, and shows it in a small window:

- What is clearly wrong is already corrected, with your own word crossed out next to it: typos, mixed-up words, missing commas and text
  typed on the wrong keyboard layout.
- What may be right is only underlined, such as slang. Names it does not know are left alone.
- Click a marked word, or go to it with **Tab** and press **Enter**, to choose something else, keep your own, or add it to your words.
  In 1.6-blood, the places are listed below the text instead.

<img src="docs/fix.png" width="600" alt="The window Fix my message, with the corrected text on top and a list of the five mistakes, each with words to choose from">

**Enter** puts the corrected text in place of yours, and **Esc** leaves it as it was. Nothing leaves your computer, and links, code and @mentions
are not touched. Like with rewriting, formatting such as bold is lost. It follows the switches for punctuation, mixed-up words and keyboard layouts in Settings, Typing.

## Rewrite with AI

Optional, and off until you set it up in Settings, **AI rewriting** (**AI models** in 1.6-blood). Choose where the AI runs:

- **Anthropic** or **OpenRouter**: paste an API key from your account there. You pay them for each rewrite.
- **On this computer**: free and private. The list shows the models of [Ollama](https://ollama.com), LM Studio and llama.cpp while they run, the model files already on your disk, and 11 to download. See [Choose a model](#choose-a-model).
  A model file is started with your [llama.cpp](https://github.com/ggml-org/llama.cpp) when you rewrite, and closed after five minutes without work. Use **Another server** for other programs with an OpenAI-compatible server.

### Our own models

*In 1.6-blood.* Two models made for this app, for English, Ukrainian and Russian. Both are free to use (Apache 2.0) and run on your computer with llama.cpp:

| Model | For | Download |
|---|---|---|
| [Endless 2B](https://huggingface.co/Amoralchik/endless-2b) | Rewriting and grammar | 1.3 GB |
| [Endless 0.8B](https://huggingface.co/Amoralchik/endless-0.8b) | Next words and autocomplete | 501 MB |

The page **AI models** has one list for both jobs. Any model on this computer can do either, or both: press **Next words** or **Rewriting** next to it.

<img src="docs/models.png" width="700" alt="The page AI models, with a model for next words, a model for rewriting, and Endless 2B as the first one to download">

### Choose a model

**Change** on the pages Local model and AI rewriting, or **Compare models** on the page AI models of 1.6-blood, compares the model you use with two others: the memory it needs, whether that fits your computer, its languages and its licence.
Switch between suggestions and rewriting at the top. **More models** opens the whole list, where you can search by name, maker, licence or program (`gemma3` also finds *gemma-3-4b*), download, delete, or add a GGUF file of your own.
Only the recommended models have been tested with this app so far. The language counts come from their makers, and memory is an estimate. Newer models may need a newer llama.cpp.

### Services with a key

**Save key** checks the key and stores it encrypted. Search for a model below it, and press **Test** to see that it works and how long it takes.
Models that always think before they answer can take a minute; the list marks them for OpenRouter. All others are told not to think, which is much faster.

### Rewrite a text

Press **Ctrl+Alt+I** in a text box. It takes the selected text, or everything in the box when nothing is selected, up to
10,000 characters. Choose a style (Improve, Only fix mistakes, Simple, Business, Academic, Casual, LARP) and a tone, press
**Enter** to rewrite, look at the result, and press **Enter** again to replace your text. **Esc** leaves it as it was.
Formatting such as bold is lost in rewritten text.

**LARP** writes hype for X: a big product launch for something you made, or a must-see post about something you found.

**Your own styles**: in Settings, **My AI styles**, write what the AI should do in your own words, such as *Translate to English and keep it casual*.
It then appears next to the other styles. There are examples to start from. Your instruction comes before the usual rules, so it may also ask for another language or a joke.

<img src="docs/rewrite.png" width="600" alt="The rewriting window with a choice of styles and tones, and the rewritten text">

## Settings

In 1.6-blood, press **Ctrl+K** and type what you are looking for.

**Typing**: which key takes the highlighted word (Tab, Enter, Tab or Enter, Right arrow, Ctrl+Space, or only after Up),
automatic fixes on space (clear-cut commas included), punctuation, noticing mixed-up words, suggesting the next word, learning your own phrases, noticing the wrong keyboard layout and switching it, the space after a chosen word, pausing in full-screen games, telling screen readers about suggestions, starting with Windows, and the keys that work in every app. Click a combination there to choose another,
for example when another program already uses it.

**Learn my own phrases**, on the Typing page, remembers which word you type after each word and after each pair of words, and offers it first next time.
What followed the same two words once is offered first; what followed only the same single word has to come twice, and until then it comes last.
It learns when a message or text is finished, leaves out words that look like typos, and never offers rude words by itself. It works in every language, also without **Add next words**.
**Forget all phrases** below the switch deletes them at once. Switching it off stops learning and offering, but keeps what is there.

**Look**: light, dark or the same as Windows, and the colour of the highlighted word, switches and buttons: one of eight, or your Windows colour. The suggestions, both windows and the menu all follow it. A Windows contrast theme always goes first.

**Backup and about**: **Back up** saves your words, typos, shortcuts, AI styles and settings in one file, and **Restore** brings them back, for example on a new computer.
Restoring adds to what you have and deletes nothing. Settings are taken from the backup, and so are shortcuts and styles with the same name. A copy of how it was before is kept in the folder of your settings.
The file is not encrypted. API keys, downloaded languages and learned phrases are not in it, so add those again; phrases are left out because they say more about your messages. An address for a local AI is only restored if it is on this computer.
The page also has the version, what changed in it, links to this project, and the licences. **Check for updates** there asks GitHub for the newest version when you press it, and offers to open the download page. It never checks or installs by itself.
Enter takes a word only when it looks unfinished or misspelled, so on a finished word it still sends your message.
Automatic fixes only touch words with one clear answer; anything less certain stays a suggestion.
With automatic fixes, **Backspace** right after a fix brings your text back, and that word is never fixed by itself again.
To change that, delete it in Settings, My words. A comma, full stop or shortcut you take back is left alone until a restart.

**Languages**: English, Russian and Ukrainian are included. 28 more can be downloaded. The language is recognised from
the letters and the keyboard layout, and languages in the Latin alphabet can be mixed freely. Typo fixes are best when the
language is also added in Windows, because its spell checker is used too. The gear next to a language opens the settings that are only for it; so far Ukrainian has them.

**Add next words** is an optional download of up to 100 MB for each language. The app reads film subtitles while they arrive, keeps
only a list of a few MB saying which words follow each other, and uses it to pick better words and suggest the next one.

<img src="docs/languages.png" width="700" alt="The Languages page, with English, Russian and Ukrainian switched on and more to download">

**Local model** (in 1.6-blood a part of **AI models**): optional, and off until you set it up. A small AI model, usually Gemma 3 270M, reads the sentence so far and picks the suggestions that fit it.
It needs [llama.cpp](https://github.com/ggml-org/llama.cpp), a free program. The page says whether you have it, lets you choose another copy, and downloads the model (292 MB) or [another one](#choose-a-model) under 2 GB.
In a test with Gemma 3 270M and 40 chat sentences for each language, the right next word was among the three suggestions 44% of the time instead of 23% in English, and 22% instead of 20% in Russian. After two letters the right
word came first 40% instead of 34% in English, 38% instead of 31% in Russian, and 35% instead of 33% in Ukrainian. Next words in Ukrainian and all other languages do not use it.
It runs on the processor, and Gemma 3 270M uses about 550 MB of memory while it is on. It never makes an automatic fix by itself.

**My words**: find, add, edit and delete your own words. Words you take from the suggestions are added by themselves.
The typos you corrected are listed below them, and can be deleted. So are the words you brought back after an automatic fix.

**My typos**: the mistakes you make most, and how often you fixed each one. Automatic fixes are not counted. **Practise** starts a round of about a minute with your six most frequent ones: type each word once
while you see it, and later from memory.

**Shortcuts**: short words, letters only, and the text each stands for, up to 300 characters. If automatic fixes are on, space
puts the text in by itself, and **Backspace** right after it brings the short word back. Texts with emoji always wait for you to take them. A text is one line, because Enter would send your
message in a chat; pasted lines are joined with commas. The app never corrects a text it put in.

Suggestions are off at first in terminals, code editors and password managers.

They also pause while a full-screen game is in front, so **Tab** and the other keys reach the game. Only the three **Ctrl+Alt** combinations still work. The icon near the clock turns grey until you leave the game. A game counts when it is in the list
Windows keeps for its Game Bar, comes from Steam, or takes over the whole screen by itself. For a game that is missed, right-click the icon after typing in it and switch off **Suggest in**.
To get suggestions in the chat of a game, switch off **Pause in full-screen games** in Settings, Typing.

Windows adds words you type often to your personal dictionary, typos included. Endless Write knows this and still
offers a fix when such a word is one slip away from a common one.

## Privacy

To notice similar programs, the app compares the names of your running programs with a short list, once a minute. It keeps only which of those it has told you about.

The app sees key presses, because that is how it knows the current word. It keeps the last 200 characters in memory only,
and forgets them when you press Enter, click, or change windows. It also counts words it does not know, in memory only and never from password boxes or apps where suggestions are off, until it closes. It uses the internet only when you press Download in Languages, to fetch that word list from GitHub, or **Add next words**, to fetch subtitles from the OPUS collection, when you download a model from Hugging Face, when you press **Check for updates**, and for AI rewriting.

**Learned phrases** are off until you switch them on. The app then saves words together with the one or two words typed before them, and how often. From enough of these somebody could
piece together parts of your messages, so the file is encrypted for your Windows account, which keeps out other accounts but not programs running as you. It is never sent anywhere and is not in backups.
Only letters are learned, no numbers, addresses, links or @names, and nothing from password boxes, from your shortcut texts, or from apps where suggestions are off. Something secret that you type as ordinary words
in an ordinary text box is learned like any other text. **Forget all phrases** in Settings, Typing deletes the file. At most 20,000 entries are kept.

**In 1.6-blood**, underlining mistakes reads the whole text of the box you are in, up to 10,000 characters. It stays in memory, goes nowhere but to the model on this computer, and is forgotten when another text box gets the keyboard.
Password boxes, address bars and apps where suggestions are off are not read. Switch it off in Settings, Typing.

The local model gets the text before the caret, up to those 200 characters. It runs in llama.cpp on this computer, which only accepts questions from this app. To list models for rewriting, the AI rewriting page asks Ollama, LM Studio and llama.cpp on this computer what they have, and looks at the model files in their folders.

AI rewriting sends the text shown in its window to the service you chose, and only after you press Rewrite; after that,
choosing another style or tone sends it again. With a model on this computer, nothing leaves it. The list of models is fetched from the service, without any of your text. API keys are saved encrypted for your
Windows account. For fixing and rewriting, the text is read with copy and paste, so it can show up in the Win+V clipboard history; what was on the clipboard is put back. Password boxes are ignored.
Saved in `%LOCALAPPDATA%\EndlessWrite` (`EndlessWriteBlood` in the Blood version): your settings, the words you added or picked, the typos you corrected, with how often, the words you brought back after an automatic fix, your shortcuts with their texts, your own AI styles, your phrases if you switched them on, downloaded languages, and a small log that never contains text.
None of this is encrypted except the API keys and the phrases, so do not make a shortcut for a password.

## Limits

- Apps running as administrator are invisible to it, unless you run it as administrator too.
- Apps that tell Windows nothing about their text box (some games) get no suggestions.
- In forms, Tab takes the suggestion while the strip is visible. Press Esc first to move to the next field.

## For developers

This is about the C# version; [`blood/README.md`](blood/README.md) explains the other one.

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
| `src/Shortcuts.cs` | Short words that stand for a longer text |
| `src/Mixups.cs` | Real words in the wrong place |
| `src/Pairs.cs` | Which words follow each other |
| `src/Phrases.cs` | The user's own phrases |
| `src/Llama.cs` | Finds and starts llama.cpp, and downloads models |
| `src/LocalModels.cs` | Finds models on this computer, and runs one for rewriting |
| `src/ModelPicker.cs` | The panel that compares and lists models |
| `src/Predictor.cs` | Runs the local model and asks which words fit |
| `src/Games.cs` | Notices a full-screen game |
| `src/Rivals.cs` | Notices similar programs that are running |
| `src/HotKey.cs` | The key combinations that work in every app |
| `src/Spoken.cs` | What screen readers get from the strip |
| `src/Layouts.cs` | Text typed on the wrong keyboard layout |
| `src/Punctuation.cs` | Commas and sentence ends |
| `src/Packs.cs` | Downloads and cleans languages |
| `src/Practice.cs` | A round of practice with the user's own typos |
| `src/Backup.cs` | Saves and restores everything the user collected |
| `src/Updates.cs` | Looks for a newer version, when asked |
| `src/Ai.cs` | Talks to the AI services |
| `src/OwnStyles.cs` | The user's own instructions for the AI |
| `src/Passage.cs` | Reads and replaces the text to fix or rewrite |
| `src/Proofreader.cs` | Finds the mistakes in a whole text |
| `src/Checker.xaml`, `Checker.cs` | The window that fixes a whole message |
| `src/Rewriter.xaml`, `Rewriter.cs` | The rewriting window |
| `src/Styles.xaml`, `Ui.cs` | What the windows share |
| `src/SettingsWindow.xaml`, `SettingsWindow.cs` | The settings window |
| `CHANGELOG.md` | What changed; shown on the last page of the settings |
| `docs` | The logo and the pictures on this page |
| `blood` | The version in Blood |
| `src/Popup.cs`, `TrayMenu.cs`, `App.cs`, `Settings.cs` | The strip, the menu, the app itself, the options |

## Credits

Word lists: [FrequencyWords](https://github.com/hermitdave/FrequencyWords) by Hermit Dave, CC BY-SA 4.0. See `data/ATTRIBUTION.md`.

Next words: made on your computer from the [OpenSubtitles](https://opus.nlpl.eu/OpenSubtitles-v2018.php) corpus of
[OPUS](https://opus.nlpl.eu), with text from [OpenSubtitles.org](http://www.opensubtitles.org/). None of it comes with the app.

## Licence

The code is MIT (`LICENSE`). The word lists in `data` are CC BY-SA 4.0 (`data/ATTRIBUTION.md`).
