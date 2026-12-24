# Endless Write

![Endless Write, with a strip of word suggestions below the name](docs/banner.png)

Phone-style word suggestions and typo fixes for Windows, in any text box, including apps where the
Windows suggestions do not work, such as Discord. It runs offline. If you like, AI can also rewrite what you wrote.

## Start

Download the zip from [Releases](https://github.com/Amoralchik/endless-write/releases/latest) and unpack all of it into a
folder that will stay there. It needs 64-bit Windows 10 or 11 and nothing else. Windows may warn you about it:
[why, and what you can do](#can-i-trust-it).

Double-click **`EndlessWrite.exe`**. A blue-violet icon <img src="docs/logo.svg" width="16" height="16" alt=""> appears near the clock. Click it for the settings, or right-click it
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
Key presses arrive in `src/Keyboard.cs`, and only `src/Packs.cs`, `src/Updates.cs`, `src/Ai.cs` and, to download models, `src/Llama.cs` connect to the internet.

**About the blue window, "Windows protected your PC".** Windows shows it for programs that are not signed and that few people have
downloaded yet. It does not mean that something bad was found. If you are happy with where your copy came from, choose **More info**, then
**Run anyway**. If you are not, build it yourself. If Smart App Control is on in Windows 11, it may block the app with no such
choice. Do not switch it off just for this app.

## Use

<img src="docs/typing.png" width="660" alt="The Typing page of the settings, with a preview of the suggestions for a misspelled word">

Just type. A small strip of suggestions appears above the caret, or below it while Windows' own suggestions are
also switched on. To see only one strip, right-click the icon and choose **Windows suggestions are on too**.

| Key | What it does |
|---|---|
| **Tab** (can be changed) | Take the highlighted word |
| **Up**, then **Left / Right**, **Enter** | Choose another word |
| **Left / Right** without **Up** | The same, if switched on in Settings, Typing |
| **Esc** | Hide the strip for this word |
| Mouse click | Take that word |
| **Ctrl+Alt+O** (can be changed) | Turn suggestions on or off, like the switch at the bottom left of the settings |
| **Ctrl+Alt+F** (can be changed) | Fix the whole message, see [below](#fix-a-whole-message) |
| **Ctrl+Alt+I** (can be changed) | Rewrite text with AI, once it is set up |

- Misspelled beginnings work too: `definat` suggests *definitely*.
- It can look at the word before: after *good*, `mo` offers *morning*. After a space it suggests the next word. For this, press **Add next words** for your languages in Settings, Languages.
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

## Fix a whole message

Typed fast and only looked up at the end? Press **Ctrl+Alt+F** before you send. It checks the selected text, or everything in the
box when nothing is selected, and shows it in a small window:

- What is clearly wrong is already corrected, with your own word crossed out next to it: typos, mixed-up words, missing commas and text
  typed on the wrong keyboard layout.
- What may be right is only underlined, such as slang. Names it does not know are left alone.
- Click a marked word, or go to it with **Tab** and press **Enter**, to choose something else, keep your own, or add it to your words.

**Enter** puts the corrected text in place of yours, and **Esc** leaves it as it was. Nothing leaves your computer, and links, code and @mentions
are not touched. Like with rewriting, formatting such as bold is lost. It follows the switches for punctuation, mixed-up words and keyboard layouts in Settings, Typing.

## Rewrite with AI

Optional, and off until you set it up in Settings, **AI rewriting**. Choose where the AI runs:

- **Anthropic** or **OpenRouter**: paste an API key from your account there. You pay them for each rewrite.
- **On this computer**: free and private. The list shows the models of [Ollama](https://ollama.com), LM Studio and llama.cpp while they run, the model files already on your disk, and one to download.
  A model file is started with your [llama.cpp](https://github.com/ggml-org/llama.cpp) when you rewrite, and closed after five minutes without work. Use **Another server** for other programs with an OpenAI-compatible server.

**Save key** checks the key and stores it encrypted. Search for a model below it, and press **Test** to see that it works and how long it takes.
Models that always think before they answer can take a minute; the list marks them for OpenRouter. All others are told not to think, which is much faster.

Then press **Ctrl+Alt+I** in a text box. It takes the selected text, or everything in the box when nothing is selected, up to
10,000 characters. Choose a style (Improve, Only fix mistakes, Simple, Business, Academic, Casual, LARP) and a tone, press
**Enter** to rewrite, look at the result, and press **Enter** again to replace your text. **Esc** leaves it as it was.
Formatting such as bold is lost in rewritten text.

**LARP** writes hype for X: a big product launch for something you made, or a must-see post about something you found.

**Your own styles**: in Settings, **My AI styles**, write what the AI should do in your own words, such as *Translate to English and keep it casual*.
It then appears next to the other styles. There are examples to start from. Your instruction comes before the usual rules, so it may also ask for another language or a joke.

<img src="docs/rewrite.png" width="680" alt="The rewriting window with a choice of styles and tones, and the rewritten text">

## Settings

**Typing**: which key takes the highlighted word (Tab, Enter, Tab or Enter, Right arrow, Ctrl+Space, or only after Up),
automatic fixes on space (clear-cut commas included), punctuation, noticing mixed-up words, suggesting the next word, noticing the wrong keyboard layout and switching it, the space after a chosen word, starting with Windows, and the keys that work in every app. Click a combination there to choose another,
for example when another program already uses it.

**Look**: light, dark or the same as Windows, and the colour of the highlighted word, switches and buttons: one of eight, or your Windows colour. The suggestions, both windows and the menu all follow it.

**Backup and about**: **Back up** saves your words, typos, shortcuts, AI styles and settings in one file, and **Restore** brings them back, for example on a new computer.
Restoring adds to what you have and deletes nothing. Settings are taken from the backup, and so are shortcuts and styles with the same name. A copy of how it was before is kept in the folder of your settings.
The file is not encrypted. API keys and downloaded languages are not in it, so add those again. An address for a local AI is only restored if it is on this computer.
The page also has the version, what changed in it, links to this project, and the licences. **Check for updates** there asks GitHub for the newest version when you press it, and offers to open the download page. It never checks or installs by itself.
Enter takes a word only when it looks unfinished or misspelled, so on a finished word it still sends your message.
Automatic fixes only touch words with one clear answer; anything less certain stays a suggestion.
With automatic fixes, **Backspace** right after a fix brings your text back, and that word is never fixed by itself again.
To change that, delete it in Settings, My words. A comma, full stop or shortcut you take back is left alone until a restart.

**Languages**: English, Russian and Ukrainian are included. 28 more can be downloaded. The language is recognised from
the letters and the keyboard layout, and languages in the Latin alphabet can be mixed freely. Typo fixes are best when the
language is also added in Windows, because its spell checker is used too.

**Add next words** is an optional download of up to 100 MB for each language. The app reads film subtitles while they arrive, keeps
only a list of a few MB saying which words follow each other, and uses it to pick better words and suggest the next one.

<img src="docs/languages.png" width="660" alt="The Languages page, with English, Russian and Ukrainian switched on and more to download">

**Local model**: optional, and off until you set it up. A small AI model (Gemma 3 270M) reads the sentence so far and picks the suggestions that fit it.
It needs [llama.cpp](https://github.com/ggml-org/llama.cpp), a free program. The page says whether you have it, lets you choose another copy, and downloads the model (292 MB).
In a test with 40 chat sentences for each language, the right next word was among the three suggestions 44% of the time instead of 23% in English, and 22% instead of 20% in Russian. After two letters the right
word came first 40% instead of 34% in English, 38% instead of 31% in Russian, and 35% instead of 33% in Ukrainian. Next words in Ukrainian and all other languages do not use it.
It runs on the processor, and uses about 550 MB of memory while it is on. It never makes an automatic fix by itself.

**My words**: find, add, edit and delete your own words. Words you take from the suggestions are added by themselves.
The typos you corrected are listed below them, and can be deleted. So are the words you brought back after an automatic fix.

**My typos**: the mistakes you make most, and how often you fixed each one. Automatic fixes are not counted. **Practise** starts a round of about a minute with your six most frequent ones: type each word once
while you see it, and later from memory.

**Shortcuts**: short words, letters only, and the text each stands for, up to 300 characters. If automatic fixes are on, space
puts the text in by itself, and **Backspace** right after it brings the short word back. Texts with emoji always wait for you to take them. A text is one line, because Enter would send your
message in a chat; pasted lines are joined with commas. The app never corrects a text it put in.

Suggestions are off at first in terminals, code editors and password managers.

Windows adds words you type often to your personal dictionary, typos included. Endless Write knows this and still
offers a fix when such a word is one slip away from a common one.

## Privacy

The app sees key presses, because that is how it knows the current word. It keeps the last 200 characters in memory only,
and forgets them when you press Enter, click, or change windows. It uses the internet only when you press Download in Languages, to fetch that word list from GitHub, or **Add next words**, to fetch subtitles from the OPUS collection, when you download a model from Hugging Face, when you press **Check for updates**, and for AI rewriting.

The local model gets the text before the caret, up to those 200 characters. It runs in llama.cpp on this computer, which only accepts questions from this app. To list models for rewriting, the AI rewriting page asks Ollama, LM Studio and llama.cpp on this computer what they have, and looks at the model files in their folders.

AI rewriting sends the text shown in its window to the service you chose, and only after you press Rewrite; after that,
choosing another style or tone sends it again. With a model on this computer, nothing leaves it. The list of models is fetched from the service, without any of your text. API keys are saved encrypted for your
Windows account. For fixing and rewriting, the text is read with copy and paste, so it can show up in the Win+V clipboard history; what was on the clipboard is put back. Password boxes are ignored.
Saved in `%LOCALAPPDATA%\EndlessWrite`: your settings, the words you added or picked, the typos you corrected, with how often, the words you brought back after an automatic fix, your shortcuts with their texts, your own AI styles, downloaded languages, and a small log that never contains text.
None of this is encrypted except the API keys, so do not make a shortcut for a password.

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
| `src/Shortcuts.cs` | Short words that stand for a longer text |
| `src/Mixups.cs` | Real words in the wrong place |
| `src/Pairs.cs` | Which words follow each other |
| `src/Llama.cs` | Finds and starts llama.cpp, and downloads models |
| `src/LocalModels.cs` | Finds models on this computer, and runs one for rewriting |
| `src/Predictor.cs` | Runs the local model and asks which words fit |
| `src/HotKey.cs` | The key combinations that work in every app |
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
| `src/Popup.cs`, `TrayMenu.cs`, `App.cs`, `Settings.cs` | The strip, the menu, the app itself, the options |

## Credits

Word lists: [FrequencyWords](https://github.com/hermitdave/FrequencyWords) by Hermit Dave, CC BY-SA 4.0. See `data/ATTRIBUTION.md`.

Next words: made on your computer from the [OpenSubtitles](https://opus.nlpl.eu/OpenSubtitles-v2018.php) corpus of
[OPUS](https://opus.nlpl.eu), with text from [OpenSubtitles.org](http://www.opensubtitles.org/). None of it comes with the app.

## Licence

The code is MIT (`LICENSE`). The word lists in `data` are CC BY-SA 4.0 (`data/ATTRIBUTION.md`).
