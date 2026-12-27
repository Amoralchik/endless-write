"""Teaches Qwen3.5 0.8B Base how people write messages, with LoRA, so that it guesses the next words better.
Run it with the Python of Unsloth: python train_next.py [--steps N] [--resume]"""
import argparse, json, math, os, random, re, time
os.environ.setdefault("UNSLOTH_GC_KEEP_MAX_GB", "1")
import unsloth  # First: it makes this model several times faster.
import torch
from unsloth import FastLanguageModel
from common import WORK

p = argparse.ArgumentParser()
p.add_argument("--steps", type=int, default=0); p.add_argument("--resume", action="store_true"); p.add_argument("--out", default="lora-next")
p.add_argument("--batch", type=int, default=32); p.add_argument("--rate", type=float, default=2e-4); p.add_argument("--rank", type=int, default=64)
a = p.parse_args()
torch.manual_seed(7); out = WORK / a.out; out.mkdir(exist_ok=True); rng = random.Random(7)

model, tokenizer = FastLanguageModel.from_pretrained(str(WORK / "base08"), max_seq_length=512, dtype=torch.bfloat16, load_in_4bit=False)
tok = getattr(tokenizer, "tokenizer", tokenizer)
model = FastLanguageModel.get_peft_model(model, r=a.rank, lora_alpha=a.rank, lora_dropout=0, bias="none", use_gradient_checkpointing="unsloth", random_state=7,
    target_modules=["q_proj", "k_proj", "v_proj", "o_proj", "gate_proj", "up_proj", "down_proj", "in_proj_qkv", "in_proj_z", "in_proj_b", "in_proj_a", "out_proj"])
assert not [n for n, w in model.named_parameters() if w.requires_grad and "visual" in n]
end = tok.convert_tokens_to_ids("<|endoftext|>")
print("trains", sum(w.numel() for w in model.parameters() if w.requires_grad) // 1000, "thousand numbers, ends with", end, flush=True)

def encode(text):
    # The app asks with the last 200 characters, which may begin in the middle of a message.
    if len(text) > 120 and rng.random() < 0.15:
        spaces = [m.end() for m in re.finditer(" ", text[: len(text) // 2])]
        if spaces: text = text[rng.choice(spaces):]
    return tok(text, add_special_tokens=False)["input_ids"][:200] + [end]

load = lambda name: [encode(json.loads(l)["text"]) for l in open(WORK / f"{name}.jsonl", encoding="utf-8")]
train, valid = load("next-train"), load("next-valid")
print("rows", len(train), "mean", sum(map(len, train)) // len(train), "longest", max(map(len, train)), flush=True)

def loss_of(rows, teach=False):
    """The mean over all pieces, in parts: the vocabulary is so large that its scores for a whole batch do not fit."""
    count = sum(len(x) - 1 for x in rows); whole = 0.0
    for i in range(0, len(rows), 8):
        loss = loss_sum(rows[i:i + 8]) / count
        if teach: loss.backward()
        whole += loss.item()
    return whole

def loss_sum(rows):
    long = max(map(len, rows)); ids = torch.full((len(rows), long), end); want = torch.full((len(rows), long), -100); mask = torch.zeros(len(rows), long, dtype=torch.long)
    for i, x in enumerate(rows): ids[i, :len(x)] = torch.tensor(x); want[i, :len(x)] = torch.tensor(x); mask[i, :len(x)] = 1
    with torch.autocast("cuda", torch.bfloat16): logits = model(input_ids=ids.cuda(), attention_mask=mask.cuda(), use_cache=False).logits
    return torch.nn.functional.cross_entropy(logits[:, :-1].float().flatten(0, 1), want[:, 1:].flatten().cuda(), reduction="sum")

def batches():
    order = list(range(len(train))); rng.shuffle(order); found = []
    for i in range(0, len(order), a.batch * 50):
        part = sorted(order[i:i + a.batch * 50], key=lambda k: len(train[k]))
        found += [part[j:j + a.batch] for j in range(0, len(part), a.batch)]
    rng.shuffle(found)
    return found

@torch.no_grad()
def check():
    model.eval(); r = sum(loss_of(valid[i:i + 32]) for i in range(0, len(valid), 32)) / math.ceil(len(valid) / 32); model.train(); return r

plan = batches(); total = a.steps or len(plan); warm = min(100, total // 10 + 1)
weights = [w for w in model.parameters() if w.requires_grad]
opt = torch.optim.AdamW(weights, lr=a.rate, weight_decay=0.01)
sched = torch.optim.lr_scheduler.LambdaLR(opt, lambda s: min((s + 1) / warm, 0.05 + 0.95 * 0.5 * (1 + math.cos(math.pi * min(1, s / total)))))
begin = 0
if a.resume:
    state = torch.load(out / "state.pt", weights_only=True); begin = state["step"]
    for w, saved in zip(weights, state["weights"], strict=True): w.data.copy_(saved.to(w.device))
    opt.load_state_dict(state["opt"]); sched.load_state_dict(state["sched"]); print("goes on from step", begin, flush=True)
def save(step):
    torch.save({"step": step, "weights": [w.data.cpu() for w in weights], "opt": opt.state_dict(), "sched": sched.state_dict()}, out / "state.new"); (out / "state.new").replace(out / "state.pt")
    model.save_pretrained(str(out)); tokenizer.save_pretrained(str(out))

model.train(); print(f"start, {total} steps, valid {check():.4f}", flush=True)
start, sums = time.time(), []
for step in range(begin, total):
    sums.append(loss_of([train[k] for k in plan[step]], teach=True))
    norm = torch.nn.utils.clip_grad_norm_(weights, 1.0)
    if not torch.isfinite(norm): raise SystemExit(f"broken numbers at step {step}")
    opt.step(); sched.step(); opt.zero_grad(set_to_none=True)
    if (step + 1) % 50 == 0 or step + 1 == total:
        each = (time.time() - start) / (step + 1 - begin)
        print(f"step {step + 1}/{total} loss {sum(sums) / len(sums):.4f} {each:.2f} s a step, {each * (total - step - 1) / 60:.0f} min left, {torch.cuda.max_memory_allocated() / 1e9:.1f} GB", flush=True); sums = []
    if (step + 1) % 500 == 0 or step + 1 == total: save(step + 1); print(f"saved, valid {check():.4f}", flush=True)
print("done", flush=True)
