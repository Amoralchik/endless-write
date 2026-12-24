# Word data

The word lists come from **FrequencyWords** by Hermit Dave, https://github.com/hermitdave/FrequencyWords
(`content/2018`), made from the OpenSubtitles 2018 corpus, http://opus.nlpl.eu/OpenSubtitles2018.php.
They are licensed under **CC BY-SA 4.0**, https://creativecommons.org/licenses/by-sa/4.0/.

- `en_50k.txt`, `ru_50k.txt` and `uk_50k.txt` are unmodified.
- `en.txt`, `ru.txt` and `uk.txt` are modified versions made by `tests/BuildVocabulary.cs`: misspelled and foreign words
  removed, capitals restored, counts scaled, and in English some contractions and chat words added.
  They are shared under the same licence, CC BY-SA 4.0.
- The optional local model, Gemma 3 270M by Google, is not part of this project, and neither is Gemma 3 4B, offered for rewriting. The app downloads them from https://huggingface.co/ggml-org
  under the Gemma Terms of Use, https://ai.google.dev/gemma/terms.
- Languages downloaded in the app come from the same place under the same licence.

`en.fix.txt`, `ru.fix.txt` and `uk.fix.txt` were written for this project. The app reads only the short names (`en.txt`); the `_50k` files are for rebuilding them.
