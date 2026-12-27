# Training the models of Endless Write

Two small models, trained on one RTX 3060 (12 GB) with [Unsloth](https://github.com/unslothai/unsloth) and LoRA:

- **Endless 2B**, from Qwen3.5 2B: corrects mistakes for the underlines, and rewrites text in the rewriting window.
- **Endless 0.8B**, from Qwen3.5 0.8B Base: guesses the next words and writes the grey autocomplete.

Both are for English, Ukrainian and Russian, and run in llama.cpp. Everything the scripts make goes to `work/`, which is
not committed.

## Results

On test messages that no model ever saw while training, asked exactly as the app asks. "Fixed" counts messages that came
back completely right.

| Corrections | Qwen3.5 2B (untuned) | Endless 2B | Qwen3.5 4B | Gemma 3 4B |
|---|---|---|---|---|
| Handwritten chat messages, fixed (`test.tsv`) | 49 of 75 | 69 of 75 | 64 of 75 | 69 of 75 |
| Grammar, fixed (`test2.tsv`) | 29 of 59 | 46 of 59 | 46 of 59 | 41 of 59 |
| Larger test, fixed (`work/big.tsv`) | 162 of 400 | 244 of 400 | 199 of 400 | 188 of 400 |
| Correct text changed anyway, of 139 | 17 | 7 | 26 | 34 |
| Time per message, RTX 3060 | 0.10 s | 0.11 s | 0.20 s | 0.19 s |

The larger test favours Endless 2B: 300 of its 500 messages have typos made the same way as those of the training. On its
200 texts corrected by people (CoEdIT and the UA-GEC test set), Endless 2B fixed 72 of 175 and the untuned 2B 49.
`BASE=base export.py none qwen3.5-2b-untuned ...` makes the untuned file.

In rewriting, judged blind on 35 messages, it was about as good as Qwen3.5 4B: better with the built-in styles, worse
with styles of one's own.

| Endless 0.8B, letters saved per 100 pauses | Qwen3.5 0.8B Base | Endless 0.8B |
|---|---|---|
| Chat messages in English / Ukrainian / Russian | 156 / 48 / 67 | 374 / 234 / 275 |
| Text by people in English / Ukrainian / Russian | 223 / 69 / 134 | 225 / 65 / 148 |

The chat messages of the test were written by the same model as those of the training, which flatters Endless 0.8B. On
text by people it is about as good as before.

## Steps

Python 3.10 or newer for the scripts that only prepare and measure, and the Python of Unsloth Studio for `train*.py` and
`export.py`. The base models go to `work/base` (Qwen/Qwen3.5-2B) and `work/base08` (Qwen/Qwen3.5-0.8B-Base); the data
to `work/raw` (see Data).

1. `python build_data.py`: typos in correct sentences, and real corrections.
2. `python make.py --model mistralai/mistral-5-flash --grammar 10000 --rewrites 8000 --budget 5`: a larger model writes
   grammar mistakes and rewrites. It reads an OpenRouter key from `work/key.txt`, which PowerShell encrypts for one Windows
   account: `Read-Host -AsSecureString | ConvertFrom-SecureString | Set-Content work\key.txt`. It stops at the budget, in dollars.
3. `./night.sh`: mixes it all (`mix.py`), trains Endless 2B (`train.py`), makes the GGUF files (`export.py`) and runs
   the tests (`evaluate.py`). It goes on where it stopped when it is started again.
4. For Endless 0.8B: `python make.py ... --chats 60000 --budget 4`, `python build_next.py`, `train_next.py`, then
   `BASE=base08 export.py lora-next endless-0.8b LLAMA_QUANTIZE Q4_0 Q8_0` and `evaluate_next.py`.

`compare_rewrites.py` lets two models rewrite the same messages and writes them in random order, for judging blind.

## What leaves the computer

Only for `make.py`: sentences from Tatoeba and instructions, sent to the model on OpenRouter. The messages it rewrites
are ones it invented itself. `typos.py` reads the typos that the app learned on this computer, but uses only how often
each kind of slip happens (letters swapped, left out, added or a neighbour key), never the words.

## Data

- [Tatoeba](https://tatoeba.org) sentences, CC BY 2.0 FR.
- [UA-GEC](https://github.com/grammarly/ua-gec) by Grammarly, CC BY 4.0: Ukrainian texts corrected by people.
- [CoEdIT](https://huggingface.co/datasets/grammarly/coedit) by Grammarly, Apache 2.0: English corrections and rewrites.
- Examples written by Mistral 5 Flash through OpenRouter.
- `test.tsv` and `test2.tsv` were written for this project. Never train on them: the scripts leave them out.
