"""Uploads big files to the orphan branch "modelle" in 90-MiB parts (GitHub allows 100 MiB per file, 2 GB per push).

  python push_payload.py <empty work folder> <repo url> <source file>=<path in the installation> [...]

Maintainer tool; users never need it. Parts are written straight into the git database, so no second copy of
the files is needed. Every batch is one commit. After a break run the same command again: finished parts are skipped.
"""
import hashlib, json, os, subprocess, sys, time

PART = 90 * 1024 * 1024
BATCH = 4
BRANCH = "modelle"


def git(*a, data=None, env=None, check=True):
    r = subprocess.run(["git", "-C", WORK, *a], input=data, capture_output=True, env={**os.environ, **(env or {})})
    if check and r.returncode:
        sys.exit(f"git {a[0]} failed: {r.stderr.decode(errors='replace')}")
    return r.stdout.decode(errors="replace").strip() if check else r


def push(commit):
    for attempt in range(12):
        r = git("push", "origin", f"{commit}:refs/heads/{BRANCH}", check=False)
        if r.returncode == 0:
            return
        print(f"  push failed ({attempt + 1}): {r.stderr.decode(errors='replace')[-300:]}", flush=True)
        time.sleep(min(120, 10 * (attempt + 1)))
    sys.exit("giving up; run again to continue")


WORK, URL, *items = sys.argv[1:]
os.makedirs(WORK, exist_ok=True)
if not os.path.exists(os.path.join(WORK, "HEAD")):
    subprocess.run(["git", "init", "-q", "--bare", WORK], check=True)
    git("config", "core.compression", "0")
    git("config", "core.bigFileThreshold", "1m")  # weights do not compress; skip delta search
    git("config", "http.postBuffer", "524288000")
    git("remote", "add", "origin", URL)

head = None
manifest = {"part_bytes": PART, "files": []}
if git("fetch", "--filter=blob:none", "--depth", "1", "origin", BRANCH, check=False).returncode == 0:
    head = git("rev-parse", "FETCH_HEAD")
    manifest = json.loads(git("show", f"{head}:manifest.json"))
index = {"GIT_INDEX_FILE": os.path.join(os.path.abspath(WORK), "payload.index")}
if os.path.exists(index["GIT_INDEX_FILE"]):
    os.remove(index["GIT_INDEX_FILE"])
if head:
    git("read-tree", head, env=index)


def commit(message):
    global head
    blob = git("hash-object", "-w", "--stdin", data=json.dumps(manifest, indent=1).encode())
    git("update-index", "--add", "--cacheinfo", f"100644,{blob},manifest.json", env=index)
    tree = git("write-tree", "--missing-ok", env=index)
    head = git("commit-tree", tree, *(["-p", head] if head else []), "-m", message)
    push(head)


for item in items:
    source, target = item.split("=", 1)
    size = os.path.getsize(source)
    entry = next((f for f in manifest["files"] if f["path"] == target), None)
    if entry and entry.get("complete") and entry["bytes"] == size:
        whole = hashlib.sha256()
        with open(source, "rb") as f:
            for b in iter(lambda: f.read(1 << 24), b""):
                whole.update(b)
        if whole.hexdigest() == entry["sha256"]:
            print(f"{target}: already there", flush=True)
            continue
    if not entry or entry.get("complete") or entry["bytes"] != size:
        if entry:
            for p in entry["parts"]:
                git("update-index", "--force-remove", p["file"], env=index)
            manifest["files"].remove(entry)
        entry = {"path": target, "bytes": size, "sha256": "", "complete": False, "parts": []}
        manifest["files"].append(entry)
    whole, n, waiting, total = hashlib.sha256(), 0, 0, (size + PART - 1) // PART
    with open(source, "rb") as f:
        while data := f.read(PART):
            whole.update(data)
            digest = hashlib.sha256(data).hexdigest()
            if n < len(entry["parts"]):
                if entry["parts"][n]["sha256"] != digest:
                    sys.exit(f"{target}: source changed since the interrupted upload")
            else:
                name = f"teile/{target}.part{n:04d}"
                blob = git("hash-object", "-w", "--stdin", data=data)
                git("update-index", "--add", "--cacheinfo", f"100644,{blob},{name}", env=index)
                entry["parts"].append({"file": name, "bytes": len(data), "sha256": digest})
                waiting += 1
            n += 1
            if waiting == BATCH and n < total:
                commit(f"{target}: Teil {n} von {total}")
                waiting = 0
                print(f"{target}: {n}/{total}", flush=True)
    entry["sha256"], entry["complete"] = whole.hexdigest(), True
    commit(f"{target}: vollstaendig")
    print(f"{target}: done {entry['sha256']}", flush=True)
print("ALL DONE")
