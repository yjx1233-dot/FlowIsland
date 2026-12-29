"""Restore only CPU monitoring dependencies from the pinned .NET Framework release."""
import hashlib
import io
from pathlib import Path
import sys
import time
import urllib.request
import zipfile

URL = ("https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/"
       "releases/download/v0.9.6/LibreHardwareMonitor.zip")
SHA256 = "086d9f1b5a99e643edc2cfaaac16051685b551e4c5ac0b32a57c58c0e529c001"


def restore(target):
    cache = Path(__file__).resolve().parents[1] / "build" / "deps" / "lhm-0.9.6.zip"
    if cache.exists():
        data = cache.read_bytes()
    else:
        for attempt in range(3):
            try:
                with urllib.request.urlopen(URL, timeout=45) as response:
                    data = response.read(8 * 1024 * 1024)
                break
            except OSError:
                if attempt == 2:
                    raise
                time.sleep(1)
    if hashlib.sha256(data).hexdigest() != SHA256:
        raise ValueError("Invalid LibreHardwareMonitor archive. Check " + str(cache))
    if not cache.exists():
        cache.parent.mkdir(parents=True, exist_ok=True)
        cache.write_bytes(data)
    with zipfile.ZipFile(io.BytesIO(data)) as package:
        for name in ("LibreHardwareMonitorLib", "System.Memory", "System.Buffers",
                     "System.Numerics.Vectors", "System.Runtime.CompilerServices.Unsafe"):
            filename = name + ".dll"
            (target / filename).write_bytes(package.read(filename))


if __name__ == "__main__":
    restore(Path(sys.argv[1]))
