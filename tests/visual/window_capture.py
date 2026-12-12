"""Keep native capture failures visible while the service releases its temporary files."""
from contextlib import contextmanager
import tempfile
import time


@contextmanager
def window_workspace(prefix, output):
    workspace = tempfile.TemporaryDirectory(prefix=prefix)
    try:
        yield workspace.name
    except Exception as error:
        failure = output / "failure.txt"
        if failure.exists():
            error.add_note(failure.read_text(encoding="utf-8-sig", errors="replace"))
        raise
    finally:
        # The desktop service can outlive a failed window by a few hundred milliseconds.
        for attempt in range(31):
            try:
                workspace.cleanup()
                break
            except PermissionError:
                if attempt == 30:
                    raise
                time.sleep(0.1)
