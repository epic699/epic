"""Compare policies on identical unseen disturbances. No model or Unity required."""
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path

from study import OUT, P, dot, generate, save


def benchmark():
    archive = OUT / "knowledge.json"
    with tempfile.TemporaryDirectory() as folder:
        dataset = Path(folder) / "cases.jsonl"
        with dataset.open("w", encoding="utf8") as stream:
            for seed in range(3000, 3100):
                print(json.dumps(generate(seed)), file=stream)
        raw = subprocess.check_output([
            dot, str(P / "bin/Debug/net8.0/Schedule.dll"), "--paired", str(dataset), str(archive)
        ], timeout=300)
    rows = [json.loads(x) for x in raw.splitlines()]
    assert [r["seed"] for r in rows] == list(range(3000, 3100))
    summary = {"knowledgeSHA256": hashlib.sha256(archive.read_bytes()).hexdigest(),
               "cases": len(rows), "fallbacks": sum(r["baseline"] == r["selected"] for r in rows)}
    for ref in ("reference", "fixedSW"):
        diffs = [r[ref] - r["reviewed"] for r in rows]
        summary[ref] = dict(wins=sum(d > 0 for d in diffs), ties=diffs.count(0),
                            losses=sum(d < 0 for d in diffs),
                            savedPercent=round(100 * sum(diffs) / sum(r[ref] for r in rows), 3))
    print(json.dumps(summary, indent=2))
    save(OUT / "review-paired.json", dict(summary=summary, rows=rows))


if __name__ == "__main__":
    benchmark()
