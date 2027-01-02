"""One bounded, disposable decoder per request. Only exit codes cross this boundary."""
import os
from pathlib import Path
import resource
import socket
import subprocess
import sys

MIB = 1024 ** 2
SOCKET = Path("/ipc/validate.sock")
RESULTS = (b"validated", b"corrupt", b"encrypted", b"unsafe", b"tooManyPages",
           b"pixelLimit", b"memoryLimit", b"unsupported")


def confined():
    try:
        return (os.getuid() != 0 and os.statvfs("/").f_flag & os.ST_RDONLY
                and os.listdir("/sys/class/net") == ["lo"]
                and 0 < int(Path("/sys/fs/cgroup/memory.max").read_text()) <= 512 * MIB
                and int(Path("/sys/fs/cgroup/memory.swap.max").read_text()) == 0
                and "NoNewPrivs:\t1" in Path("/proc/self/status").read_text())
    except (OSError, ValueError):
        return False


def restrict():
    resource.setrlimit(resource.RLIMIT_AS, (512 * MIB, 512 * MIB))
    resource.setrlimit(resource.RLIMIT_CORE, (0, 0))
    resource.setrlimit(resource.RLIMIT_FSIZE, (0, 0))


def run(data, script="validate.py", timeout=30):
    if not confined():
        return b"temporary"
    try:
        child = subprocess.run([sys.executable, "-I", "-B", script], input=data,
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                               env={}, preexec_fn=restrict, timeout=timeout)
    except subprocess.TimeoutExpired:
        return b"parserTimeout"
    code = child.returncode - 40
    return RESULTS[code] if 0 <= code < len(RESULTS) else b"corrupt"


def serve():
    SOCKET.unlink(missing_ok=True)
    with socket.socket(socket.AF_UNIX) as server:
        server.bind(str(SOCKET))
        SOCKET.chmod(0o666)
        server.listen(1)
        while True:
            connection, _ = server.accept()
            with connection:
                try:
                    connection.settimeout(5)
                    with connection.makefile("rb") as stream:
                        data = stream.read(4_000_001)
                    result = run(data) if 0 < len(data) <= 4_000_000 else b"unsupported"
                    connection.sendall(result)
                except OSError:
                    continue


if __name__ == "__main__":
    serve()
