# Word data

The word lists come from **FrequencyWords** by Hermit Dave, https://github.com/hermitdave/FrequencyWords
(`content/2018`), made from the OpenSubtitles 2018 corpus, http://opus.nlpl.eu/OpenSubtitles2018.php.
They are licensed under **CC BY-SA 4.0**, https://creativecommons.org/licenses/by-sa/4.0/.

- `en_50k.txt`, `ru_50k.txt` and `uk_50k.txt` are unmodified.
- `en.txt`, `ru.txt` and `uk.txt` are modified versions made by `tests/BuildVocabulary.cs`: misspelled and foreign words
  removed, capitals restored, counts scaled, and in English some contractions and chat words added.
  In Ukrainian, words that the source had cut at the apostrophe are joined again, with estimated counts.
  They are shared under the same licence, CC BY-SA 4.0.
- The optional AI models are not part of this project. The app downloads them from https://huggingface.co/ggml-org. Gemma 3 by Google is under the
  Gemma Terms of Use, https://ai.google.dev/gemma/terms. Gemma 4 by Google, Qwen by Alibaba and SmolLM3 by Hugging Face are under the Apache License 2.0,
  https://www.apache.org/licenses/LICENSE-2.0.
- Languages downloaded in the app come from the same place under the same licence.

`en.fix.txt`, `ru.fix.txt` and `uk.fix.txt` were written for this project. The app reads only the short names (`en.txt`); the `_50k` files are for rebuilding them.
