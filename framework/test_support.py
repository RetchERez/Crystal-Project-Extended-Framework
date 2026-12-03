"""Release short-lived Windows scanner locks on isolated test artifacts only."""
import time


def cleanup_scratch(directory):
    for attempt in range(17):
        try:
            directory.cleanup()
            return
        except OSError as error:
            if getattr(error, 'winerror', None) not in (5, 32) or attempt == 16:
                raise
            time.sleep(.125)
