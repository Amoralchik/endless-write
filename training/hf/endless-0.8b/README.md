---
license: apache-2.0
base_model: Qwen/Qwen3.5-0.8B-Base
language: [en, uk, ru]
pipeline_tag: text-generation
tags: [gguf, llama.cpp, autocomplete, next-word-prediction, ukrainian, russian]
---

# Endless 0.8B

Guesses the next words while people type messages in English, Ukrainian or Russian. Made for
[Endless Write](https://github.com/Amoralchik/endless-write), which runs it on the processor with llama.cpp, for the words it
suggests and for the rest of the sentence in grey. A LoRA fine-tune of
[Qwen3.5 0.8B Base](https://huggingface.co/Qwen/Qwen3.5-0.8B-Base), merged and converted. A base model, without a chat
template: give it the text so far.

| File | Size | |
|---|---|---|
| `endless-0.8b-Q4_0.gguf` | 501 MB | The one the results below are for. |
| `endless-0.8b-Q8_0.gguf` | 812 MB | Closer to the original, a little slower. |

## Results

Messages cut at random places; the model goes on with greedy decoding, and the grey text keeps only the words it is sure
of. Letters it saves per 100 pauses:

| | Qwen3.5 0.8B Base | Endless 0.8B |
|---|---|---|
| Chat messages in English / Ukrainian / Russian | 156 / 48 / 67 | 374 / 234 / 275 |
| Text by people in English / Ukrainian / Russian | 223 / 69 / 134 | 225 / 65 / 148 |

The chat messages of the test were written by the same model as those of the training, which flatters this model. On
text by people it is about as good as the base model. About 0.10 s for the next words and 0.30 s for 14 pieces of grey
text, on four threads of a Ryzen 7 5800X.

## Training data

- [Tatoeba](https://tatoeba.org) sentences, CC BY 2.0 FR.
- [UA-GEC](https://github.com/grammarly/ua-gec) by Grammarly, CC BY 4.0: Ukrainian texts corrected by people.
- [CoEdIT](https://huggingface.co/datasets/grammarly/coedit) by Grammarly, Apache 2.0.
- about 66,000 chat messages, written by Mistral 5 Flash (mistralai/mistral-5-flash) through OpenRouter. This part is synthetic: written by
  an AI model, not by people.

No text that a user of Endless Write typed was used. The scripts are in
[endless-write/training](https://github.com/Amoralchik/endless-write/tree/main/training).
