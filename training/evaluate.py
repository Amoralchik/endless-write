"""Measures model files on test.tsv, with --grammar on test2.tsv, or with --big on work/big.tsv, through llama.cpp, asking exactly as the app does.
python evaluate.py [--big | --grammar] LLAMA_SERVER MODEL.gguf [MODEL.gguf ...]"""
import collections, concurrent.futures, json, pathlib, socket, subprocess, sys, time, urllib.request
from common import HERE, WORK, judge, messages, test_set, tidy

def post(port, path, body=None):
    data = None if body is None else json.dumps(body).encode()
    request = urllib.request.Request(f"http://127.0.0.1:{port}{path}", data, {"Content-Type": "application/json"})
    return json.load(urllib.request.urlopen(request, timeout=120))

def measure(server, model, big=False, grammar=False):
    # The big test asks four at a time to be quick, so its times say little.
    places = 4 if big else 1
    with socket.socket() as s: s.bind(("127.0.0.1", 0)); port = s.getsockname()[1]
    log = open(WORK / "server.log", "w")
    run = subprocess.Popen([server, "-m", model, "-c", str(4096 * places), "-np", str(places), "-ngl", "99", "--reasoning-budget", "0", "--host", "127.0.0.1", "--port", str(port)], stdout=log, stderr=log)
    try:
        for _ in range(240):
            if run.poll() is not None: raise SystemExit(f"llama-server stopped, see {WORK / 'server.log'}")
            try: post(port, "/health"); break
            except OSError: time.sleep(0.5)
        ask = lambda typed: post(port, "/v1/chat/completions", {"messages": messages(typed), "chat_template_kwargs": {"enable_thinking": False}, "max_tokens": 200 + 2 * len(typed), "temperature": 0})
        ask("hello there")
        def one(row):
            start = time.perf_counter(); answer = tidy(ask(row[1])["choices"][0]["message"]["content"])
            return row, answer, time.perf_counter() - start
        rows = list(test_set(WORK / "big.tsv") if big else test_set(HERE / "test2.tsv") if grammar else test_set())
        totals, details = collections.defaultdict(lambda: collections.Counter()), []
        for (language, typed, accepted), answer, took in concurrent.futures.ThreadPoolExecutor(places).map(one, rows):
            hit, wrong, missed, right = judge(typed, answer, accepted)
            clean = accepted == [typed]
            for key in (language, "all"):
                t = totals[key]; t["hit"] += hit; t["wrong"] += wrong; t["missed"] += missed; t["ms"] += took * 1000; t["n"] += 1
                t["clean" if clean else "bad"] += 1; t["kept" if clean else "fixed"] += right
            if not right: details.append(f"{language}\t{typed}\t{answer}\t{accepted[0]}")
    finally: run.terminate(); run.wait()
    name = pathlib.Path(model).stem
    (WORK / f"wrong-{name}{'-big' if big else '-grammar' if grammar else ''}.tsv").write_text("\n".join(details), encoding="utf-8")
    print(f"\n{name}\n          fixed whole   left alone   precision  recall   F0.5   ms each")
    for key in [k for k in totals if k != "all"] + ["all"]:
        t = totals[key]; p = t["hit"] / max(1, t["hit"] + t["wrong"]); r = t["hit"] / max(1, t["hit"] + t["missed"]); f = 1.25 * p * r / max(1e-9, 0.25 * p + r)
        print(f"{key:8}  {t['fixed']:3}/{t['bad']:<3}       {t['kept']:3}/{t['clean']:<3}      {p:6.1%}   {r:6.1%}  {f:6.1%}   {t['ms'] / t['n']:.0f}", flush=True)

if __name__ == "__main__":
    WORK.mkdir(exist_ok=True)
    big = "--big" in sys.argv; grammar = "--grammar" in sys.argv; server, *models = [a for a in sys.argv[1:] if not a.startswith("--")]
    for one in models: measure(server, one, big, grammar)
