"""Puts what was learned into the base model and makes a GGUF file for llama.cpp. Works on the file itself, so little memory is
needed and nothing else of the model is lost. python export.py LORA_FOLDER NAME LLAMA_QUANTIZE [KIND ...]
With none for LORA_FOLDER it converts the base model as it is, to compare with."""
import json, pathlib, shutil, subprocess, sys, torch
from safetensors import safe_open
from safetensors.torch import save_file
from common import WORK

lora, name, quantize, *kinds = sys.argv[1:]
base = WORK / __import__("os").environ.get("BASE", "base")
lora, out = None if lora == "none" else WORK / lora, WORK / f"{name}-merged"
out.mkdir(exist_ok=True)
halves = {}
if lora:
    settings = json.loads((lora / "adapter_config.json").read_text(encoding="utf-8")); scale = settings["lora_alpha"] / settings["r"]
    assert not settings.get("use_rslora") and not settings.get("use_dora")
    with safe_open(lora / "adapter_model.safetensors", "pt") as f:
        for key in f.keys():
            target, half = key.removeprefix("base_model.model.").rsplit(".lora_", 1); halves.setdefault(target + ".weight", {})[half[0]] = f.get_tensor(key).float()
tensors, used = {}, set()
source = next(base.glob("*.safetensors"))
with safe_open(source, "pt") as f:
    for key in f.keys():
        t = f.get_tensor(key)
        if key in halves: t = (t.float() + scale * halves[key]["B"] @ halves[key]["A"]).to(t.dtype); used.add(key)
        tensors[key] = t
assert used == set(halves), sorted(set(halves) - used)[:4]
if halves: print("changed", len(used), "of", len(tensors), "parts:", sorted({k.split(".")[-2] for k in used}), "layers", len({k.split("layers.")[1].split(".")[0] for k in used}), flush=True)
save_file(tensors, out / source.name, {"format": "pt"}); del tensors
for f in base.iterdir():
    if f.suffix != ".safetensors" and f.name != "README.md": shutil.copy(f, out / f.name)
whole = WORK / f"{name}-f16.gguf"
# The converter of Unsloth joins some layers in a way that only a newer llama.cpp can read. The usual names work in both.
convert = """import runpy, sys
sys.path.insert(0, sys.argv[1])
import conversion.qwen as q
assert q.Qwen3_5TextModel._SHARED_INPUT_MERGES
q.Qwen3_5TextModel._SHARED_INPUT_MERGES = ()
sys.argv = sys.argv[1:]
runpy.run_path(sys.argv[0] + "/convert_hf_to_gguf.py", run_name="__main__")"""
subprocess.run([sys.executable, "-c", convert, str(pathlib.Path.home() / ".unsloth/llama.cpp"), str(out), "--outfile", str(whole), "--outtype", "f16", "--no-mtp"], check=True, stderr=subprocess.DEVNULL)
for kind in kinds or ["Q4_K_M"]: subprocess.run([quantize, str(whole), str(WORK / f"{name}-{kind}.gguf"), kind], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
shutil.rmtree(out); whole.unlink() # Both can be made again.
