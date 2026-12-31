"""Start RiseUp with three local models. Python 3.12+, Windows/Linux x64."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import secrets
import subprocess
import socket
import tarfile
import threading
import time
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parents[2]
WEB_PORT = 5214
CACHE = Path(os.environ.get("RISEUP_AI_HOME", Path.home() / ".riseup-ai")).resolve()
# Pinned GGUF revisions and Hugging Face LFS digests. Keep weights outside the repository.
MODELS = [
    ("ggml-org", "bge-m3", 18781,
     "ggml-org/bge-m3-Q8_0-GGUF/resolve/9eba04c5d75ba5a1595e45de734d36bef4e5cb98/bge-m3-q8_0.gguf",
     "aa473d51f451a22f0fcf39ba3330c14bed38a385712b1113440f69df4047a173"),
    ("mradermacher", "qwen3guard", 18782,
     "mradermacher/Qwen3Guard-Gen-4B-GGUF/resolve/b3b010b37c75197c5e887fa7dce9ff907d0be6ff/Qwen3Guard-Gen-4B.Q4_K_M.gguf",
     "c81d88da8e1f90a80d1b892a29fb3deac592fc5f321b35fc964a568398c1dbfb"),
    ("unsloth", "qwen3-instruct", 18783,
     "unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/a06e946bb6b655725eafa393f4a9745d460374c9/Qwen3-4B-Instruct-2507-Q4_K_M.gguf",
     "3605803b982cb64aead44f6c1b2ae36e3acdb41d8e46c8a94c6533bc4c67e597"),
]
RESTARTS, STEADY = 5, 600
# What members notice while a model is off.
WITHOUT = {
    "bge-m3": "Ask RiseUp compares spelling only and matching uses profile fields.",
    "qwen3guard": "Posts and pitch notes cannot be approved until it is back.",
    "qwen3-instruct": "Ask RiseUp still answers, but cannot look again with AI. Posts and pitch notes in Bangla or Banglish cannot be approved.",
}
BINARIES = {
    "Linux": ("ubuntu-x64.tar.gz", "e3af15e0604373e34f4bd707c98ba506541aa2dc7a6a19a2649cccfb21ff05df"),
    "Windows": ("win-cpu-x64.zip", "73bacc3f7bd1fc627a17fe660a661a9d60c1a07e08d5b1bfca2075b7d8ec97a5")
}


def download(url, path, digest):
    def valid(file):
        with file.open("rb") as stream:
            return hashlib.file_digest(stream, "sha256").hexdigest() == digest
    if path.exists() and valid(path):
        return
    print("Downloading", path.name, flush=True)
    partial = path.with_suffix(".part")
    urllib.request.urlretrieve(url, partial)
    if not valid(partial):
        raise SystemExit(f"Checksum mismatch for {path.name}")
    partial.replace(path)


def install():
    CACHE.mkdir(parents=True, exist_ok=True)
    if platform.system() not in BINARIES or platform.machine().lower() not in ("amd64", "x86_64"):
        raise SystemExit("The bundled CPU runtime supports Windows and Linux x64.")
    suffix, digest = BINARIES[platform.system()]
    archive = CACHE / ("llama-b7966-bin-" + suffix)
    download("https://github.com/ggml-org/llama.cpp/releases/download/b7966/" + archive.name, archive, digest)
    folder = CACHE / "runtime-b7966"
    if suffix.endswith(".zip"):
        with zipfile.ZipFile(archive) as package:
            package.extractall(folder)
    else:
        with tarfile.open(archive) as package:
            package.extractall(folder, filter="data")
    for file, _, _, source, digest in MODELS:
        download("https://huggingface.co/" + source, CACHE / (file + ".gguf"), digest)
    return next(folder.rglob("llama-server.exe" if os.name == "nt" else "llama-server"))


def threads():
    """One thread per physical core is fastest. The models rarely work at the same moment."""
    return os.environ.get("RISEUP_AI_THREADS") or str(min(8, max(2, (os.cpu_count() or 4) // 2)))


def require_free(ports):
    for port in ports:
        with socket.socket() as probe:
            if os.name == "nt":
                probe.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
            try:
                probe.bind(("127.0.0.1", port))
            except OSError:
                raise SystemExit(f"Port {port} is in use. RiseUp AI may already be running in another window."
                                 " Keep using that one, or close it and try again.")


def launch(binary, keyfile, model):
    file, name, port, _, _ = model
    flags = ["--embedding", "--pooling", "cls", "-ub", "2048"] if name == "bge-m3" else ["--jinja"]
    args = [str(binary), "-m", str(CACHE / (file + ".gguf")), "--alias", name, "--host", "127.0.0.1",
            "--port", str(port), "--api-key-file", str(keyfile), "--no-webui", "--log-disable",
            "-np", "1", "-c", "8192", "--poll", "0", "-t", threads(), *flags]
    env = {**os.environ, "LD_LIBRARY_PATH": str(binary.parent)}
    return subprocess.Popen(args, cwd=binary.parent, env=env)


def healthy(port):
    local = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        with local.open(f"http://127.0.0.1:{port}/health", timeout=2) as response:
            return response.status == 200
    except OSError:
        return False


def start(binary, keyfile, processes):
    # Load together: reading the files is mostly disk work.
    for model in MODELS:
        processes[model[1]] = launch(binary, keyfile, model)
    for _, name, port, _, _ in MODELS:
        for _ in range(180):
            if processes[name].poll() is not None:
                raise SystemExit(f"{name} exited. Check memory and port {port}.")
            if healthy(port):
                print(name, "ready", flush=True)
                break
            time.sleep(1)
        else:
            raise SystemExit(f"{name} did not become ready.")


def watch(binary, keyfile, processes, stopping, pause=5):
    """Restart a model that stops while RiseUp is running. Each model has its own five attempts, so one that keeps
    failing is left off without affecting the others. Ten steady minutes give a model its attempts back."""
    restarts = dict.fromkeys(processes, 0)
    started = dict.fromkeys(processes, time.monotonic())
    loading, off = set(), set()
    while not stopping.wait(pause):
        for model in MODELS:
            name = model[1]
            if name in off or stopping.is_set():
                continue
            if processes[name].poll() is None:
                if name in loading and healthy(model[2]):
                    loading.discard(name)
                    print(name, "ready again", flush=True)
                elif name not in loading and time.monotonic() - started[name] > STEADY:
                    restarts[name] = 0
                continue
            if restarts[name] == RESTARTS:
                off.add(name)
                print(f"{name} stopped {RESTARTS + 1} times and stays off. {WITHOUT[name]} The other models are still watched."
                      " Check free memory, then close this window and start again.", flush=True)
                continue
            restarts[name] += 1
            print(f"{name} stopped and is being restarted ({restarts[name]} of {RESTARTS})", flush=True)
            loading.add(name)
            started[name] = time.monotonic()
            try:
                processes[name] = launch(binary, keyfile, model)
            except OSError as error:
                print(f"{name} could not be started: {error.strerror}", flush=True)


def website(options, keyfile):
    env = {**os.environ, "Ai__LocalModels": "true", "Ai__LocalTokenFile": str(keyfile),
           "Ai__ContentSafetyProvider": "Qwen3Guard", "ASPNETCORE_ENVIRONMENT": "Development"}
    if options.database == "demo":
        # Saved user secrets can turn setup off for another database. The demo always needs its tables and accounts.
        env |= {"Database__Provider": "SqliteDemo", "Database__InitializeOnStartup": "true"}
    cmd = ["dotnet", "run", "--project", "src/RiseUp.Web.UI", "-c", "Release", "--no-launch-profile"]
    if options.no_build:
        cmd.append("--no-build")
    print(f"Starting RiseUp with the {'demo database' if options.database == 'demo' else 'database from your own settings'}."
          f" Open http://127.0.0.1:{options.port} when it says it is listening.", flush=True)
    return subprocess.call([*cmd, "--", "--urls", f"http://127.0.0.1:{options.port}"], cwd=ROOT, env=env)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--download-only", action="store_true")
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--port", type=int, default=WEB_PORT)
    parser.add_argument("--database", choices=("demo", "configured"), default="demo",
                        help="demo: SQLite with fictional accounts. configured: your saved connection and settings, unchanged.")
    parser.add_argument("--models-only", action="store_true",
                        help="run only the models, for the 'RiseUp (local AI)' profile in Visual Studio")
    options = parser.parse_args()
    # Checked before install, because Windows cannot replace the runtime files that a running copy is using.
    require_free([model[2] for model in MODELS] + ([] if options.models_only or options.download_only else [options.port]))
    binary = install()
    if options.download_only:
        return
    processes = {}
    stopping = threading.Event()
    keyfile = CACHE / "session.key"
    keyfile.write_text(secrets.token_hex(32), encoding="ascii")
    keyfile.chmod(0o600)
    watcher = threading.Thread(target=watch, args=(binary, keyfile, processes, stopping), daemon=True)
    try:
        start(binary, keyfile, processes)
        watcher.start()
        if options.models_only:
            print("The models are running. Start RiseUp in Visual Studio with the profile 'RiseUp (local AI)'."
                  " Press Ctrl+C here to stop them.", flush=True)
            while not stopping.wait(1):
                pass
        else:
            raise SystemExit(website(options, keyfile))
    except KeyboardInterrupt:
        pass
    finally:
        stopping.set()
        if watcher.is_alive():
            watcher.join(10)
        for proc in processes.values():
            if proc.poll() is None:
                proc.terminate()
            proc.wait()
        keyfile.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
