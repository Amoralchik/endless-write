"""Teaches Qwen3.5 2B to correct typing, with LoRA. Run it with the Python of Unsloth:
python train.py [--steps N] [--resume]        Everything it makes goes to work/."""
import argparse, json, math, os, random, time
os.environ.setdefault("UNSLOTH_GC_KEEP_MAX_GB", "1") # More spills into slow memory on a card of 12 GB that also draws the screen.
import unsloth  # First: it makes this model several times faster.
import torch
from unsloth import FastLanguageModel
from common import WORK, messages

p = argparse.ArgumentParser()
p.add_argument("--steps", type=int, default=0); p.add_argument("--resume", action="store_true")
p.add_argument("--batch", type=int, default=8); p.add_argument("--rate", type=float, default=2e-4); p.add_argument("--rank", type=int, default=32)
p.add_argument("--out", default="lora"); p.add_argument("--data", default="train"); p.add_argument("--valid", default="valid")
a = p.parse_args()
torch.manual_seed(7); out = WORK / a.out; out.mkdir(exist_ok=True)

model, tokenizer = FastLanguageModel.from_pretrained(str(WORK / "base"), max_seq_length=1024, dtype=torch.bfloat16, load_in_4bit=False)
tok = getattr(tokenizer, "tokenizer", tokenizer)
model = FastLanguageModel.get_peft_model(model, r=a.rank, lora_alpha=a.rank, lora_dropout=0, bias="none", use_gradient_checkpointing="unsloth", random_state=7,
    target_modules=["q_proj", "k_proj", "v_proj", "o_proj", "gate_proj", "up_proj", "down_proj", "in_proj_qkv", "in_proj_z", "in_proj_b", "in_proj_a", "out_proj"])
trained = {n.split(".")[-3] for n, w in model.named_parameters() if w.requires_grad}
bad = [n for n, w in model.named_parameters() if w.requires_grad and "visual" in n]
assert not bad, bad[:3]
print("trains", sorted(trained), sum(w.numel() for w in model.parameters() if w.requires_grad) // 1000, "thousand numbers", flush=True)

def encode(row):
    # The same form as llama.cpp gives it with enable_thinking off.
    talk = [{"role": "system", "content": row["system"]}, {"role": "user", "content": row["user"]}] if "system" in row else messages(row["typed"])
    ask = tok.apply_chat_template(talk, tokenize=False, add_generation_prompt=True, enable_thinking=False)
    q, r = tok(ask, add_special_tokens=False)["input_ids"], tok(row["meant"] + "<|im_end|>\n", add_special_tokens=False)["input_ids"]
    return q + r, len(q)

def load(name): return [encode(json.loads(line)) for line in open(WORK / name, encoding="utf-8")]
train, valid = [r for r in load(a.data + ".jsonl") if len(r[0]) <= 900], load(a.valid + ".jsonl")
print(repr(tok.decode(train[0][0])[-260:]), "| longest", max(len(x) for x, _ in train), "| mean", sum(len(x) for x, _ in train) // len(train), flush=True)

def pieces(rows):
    """Long rows in smaller groups. Together they teach the same, but need less memory at once."""
    rows = sorted(rows, key=lambda r: len(r[0])); found = [[]]
    for r in rows:
        if found[-1] and len(r[0]) * (len(found[-1]) + 1) > 2000: found.append([])
        found[-1].append(r)
    return found

def loss_of(rows, teach=False):
    """The mean over all pieces of the answers."""
    count = sum(len(x) - n for x, n in rows); whole = 0.0
    for part in pieces(rows):
        loss = loss_sum(part) / count
        if teach: loss.backward()
        whole += loss.item()
    return whole

def loss_sum(rows):
    long = max(len(x) for x, _ in rows); first = min(n for _, n in rows)
    ids = torch.full((len(rows), long), tok.pad_token_id); want = torch.full((len(rows), long), -100); mask = torch.zeros(len(rows), long, dtype=torch.long)
    for i, (x, n) in enumerate(rows): ids[i, :len(x)] = torch.tensor(x); want[i, n:len(x)] = torch.tensor(x[n:]); mask[i, :len(x)] = 1
    keep = long - first + 1
    with torch.autocast("cuda", torch.bfloat16): logits = model(input_ids=ids.cuda(), attention_mask=mask.cuda(), logits_to_keep=keep, use_cache=False).logits
    return torch.nn.functional.cross_entropy(logits[:, -keep:-1].float().flatten(0, 1), want[:, -keep + 1:].flatten().cuda(), reduction="sum")

def batches(epoch):
    """Rows of about the same length together, in random order."""
    rng = random.Random(epoch); order = list(range(len(train))); rng.shuffle(order); found = []
    for i in range(0, len(order), a.batch * 50):
        part = sorted(order[i:i + a.batch * 50], key=lambda k: len(train[k][0]))
        found += [part[j:j + a.batch] for j in range(0, len(part), a.batch)]
    rng.shuffle(found)
    return found

@torch.no_grad()
def check():
    model.eval(); r = sum(loss_of(valid[i:i + 8]) for i in range(0, len(valid), 8)) / math.ceil(len(valid) / 8); model.train()
    return r

plan = batches(0); total = a.steps or len(plan); warm = min(100, total // 10 + 1)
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
    loss = loss_of([train[k] for k in plan[step]], teach=True)
    norm = torch.nn.utils.clip_grad_norm_(weights, 1.0)
    if not torch.isfinite(norm): raise SystemExit(f"broken numbers at step {step}")
    opt.step(); sched.step(); opt.zero_grad(set_to_none=True); sums.append(loss)
    if (step + 1) % 100 == 0: torch.cuda.empty_cache()
    if (step + 1) % 50 == 0 or step + 1 == total:
        each = (time.time() - start) / (step + 1 - begin)
        print(f"step {step + 1}/{total} loss {sum(sums) / len(sums):.4f} {each:.2f} s a step, {each * (total - step - 1) / 60:.0f} min left, {torch.cuda.max_memory_allocated() / 1e9:.1f} GB", flush=True); sums = []
    if (step + 1) % 500 == 0 or step + 1 == total: save(step + 1); print(f"saved, valid {check():.4f}", flush=True)
print("done", flush=True)
