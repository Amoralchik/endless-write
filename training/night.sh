#!/bin/bash
# Trains the second round from the examples that make.py has written, exports it and runs the tests. Uses no internet.
# Goes on where it stopped when started again.
set -eo pipefail
cd "$(dirname "$0")"; export PYTHONIOENCODING=utf-8 PYTHONUTF8=1
PY=~/.unsloth/studio/unsloth_studio/Scripts/python.exe
Q=$(cygpath -m ~/.unsloth/llama.cpp/build/bin/Release/llama-quantize.exe)
S=$(cygpath -m "$LOCALAPPDATA/hermes/runtimes/llamacpp/b10964/llama-server.exe")
[ -f work/mixed.jsonl ] || python mix.py
for try in 1 2 3; do
    if [ -f work/lora2/state.pt ]; then MORE=--resume; fi
    $PY train.py --data mixed --valid mixed-valid --out lora2 $MORE >> work/train2.log 2>&1 && break
    [ $try = 3 ] && { echo "training failed three times"; exit 1; }; sleep 30
done
$PY export.py lora2 endless-2b-v2 "$Q" Q4_K_M Q8_0
for t in "" --grammar --big; do python evaluate.py $t "$S" work/endless-2b-v2-Q4_K_M.gguf; done
