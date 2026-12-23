"""Opt-in L07 smoke test for two co-resident Ollama models on the loopback server."""
import argparse
from concurrent.futures import ThreadPoolExecutor
from http.client import HTTPConnection
import json
from time import perf_counter


def request(path, body=None):
    connection = HTTPConnection("127.0.0.1", 11434, timeout=120)
    try:
        connection.request("POST" if body else "GET", path,
                           json.dumps(body) if body else None, {"Content-Type": "application/json"})
        response = connection.getresponse()
        if response.status != 200:
            raise ValueError(f"{path} returned HTTP {response.status}")
        if body and body.get("stream"):
            first = None
            text = []
            for line in response:
                item = json.loads(line)
                if value := item["message"].get("content"):
                    first = first or perf_counter()
                    text.append(value)
                if item.get("done") and item.get("done_reason") == "stop" and first:
                    return first, "".join(text), item
            raise ValueError("Incomplete chat response")
        return json.load(response)
    finally:
        connection.close()


def models():
    return {model["name"]: model["size_vram"] for model in request("/api/ps")["models"]}


def decision(model, text, expected):
    start = perf_counter()
    result = request("/v1/systemone", {
        "model": model, "state": text,
        "questions": {"blue": {"type": "noul", "instructions": "Is the box blue?"}}})
    value = float(result["answers"]["blue"]["noul"])
    return {"decision_ms": round((perf_counter() - start) * 1000),
            "decision_ok": 0 <= value <= 1 and (value >= 0.5) == expected,
            "decision_tokens": result["usage"]["input_tokens"]}


def chat(model, text, expected, prompt):
    start = perf_counter()
    messages = [{"role": "user", "content": text + " Reply with only the color of the box."}]
    if prompt == "system":
        messages = [
            {"role": "system", "content": "Extract the color of the box from the inventory document. Copy the stated color verbatim."},
            {"role": "user", "content": text}
        ]
    first, answer, result = request("/api/chat", {
        "model": model, "stream": True, "think": False,
        "format": {"type": "string", "enum": ["blue", "red", "yellow", "white"]},
        "options": {"temperature": 0, "num_ctx": 2048, "num_predict": 32},
        "messages": messages})
    return {"first_ms": round((first - start) * 1000),
            "chat_ms": round((perf_counter() - start) * 1000),
            "load_ms": round(result["load_duration"] / 1000000),
            "chat_tokens": result["prompt_eval_count"], "answer_tokens": result["eval_count"],
            "chat_ok": json.loads(answer) == ("blue" if expected else "red")}


def run():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--decision", required=True)
    parser.add_argument("--chat", required=True)
    parser.add_argument("--chat-prompt", choices=("inline", "system"), required=True)
    args = parser.parse_args()
    pair = {args.chat, args.decision}
    initial = models()
    if len(pair) != 2 or initial.keys() - pair:
        raise RuntimeError("Expected two distinct targets and no unrelated resident model")
    print(json.dumps({"initial_vram": initial, "chat_prompt": args.chat_prompt}), flush=True)
    ok = True
    with ThreadPoolExecutor(max_workers=2) as pool:
        for mode in ("sequential", "parallel"):
            for index in range(8):
                expected = index % 2 == 0
                text = ("A copy of the inventory was filed. " * (36 if index % 4 >= 2 else 0)
                        + ("The box is blue." if expected else "The box is red."))
                start = perf_counter()
                task = pool.submit(decision, args.decision, text, expected)
                if mode == "sequential":
                    task.result()
                record = chat(args.chat, text, expected, args.chat_prompt) | task.result()
                record.update(mode=mode, index=index, elapsed_ms=round((perf_counter()-start)*1000),
                              resident_vram=models())
                print(json.dumps(record), flush=True)
                if pair != record["resident_vram"].keys():
                    raise RuntimeError("Both models must remain loaded")
                ok &= record["chat_ok"] and record["decision_ok"]
    if not ok:
        raise ValueError("Incorrect answer in a paired request")


if __name__ == "__main__":
    run()
