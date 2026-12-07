import asyncio
import os
import sys


def choose_language():
    """Prompt for the interface language and return its two-letter code."""
    print("1. Español")
    print("2. English")
    while True:
        try:
            choice = input("Idioma / Language: ").strip()
        except EOFError:
            return None
        if choice in ("1", "2"):
            return "es" if choice == "1" else "en"


async def run_with_reset(run):
    """Run the adapter and report whether Ctrl+R cancelled the session."""
    if not sys.stdin.isatty():
        await run()
        return False

    import termios
    import tty

    loop = asyncio.get_running_loop()
    descriptor = sys.stdin.fileno()
    previous = termios.tcgetattr(descriptor)
    task = asyncio.create_task(run())
    reset = False

    def read_key():
        """Read available bytes without blocking the Bluetooth event loop."""
        nonlocal reset
        data = os.read(descriptor, 1024)
        if not data:
            loop.remove_reader(descriptor)
        elif b"\x12" in data:
            reset = True
            task.cancel()

    try:
        tty.setcbreak(descriptor)
        loop.add_reader(descriptor, read_key)
        try:
            await task
        except asyncio.CancelledError:
            if not reset:
                raise
    finally:
        loop.remove_reader(descriptor)
        termios.tcsetattr(descriptor, termios.TCSANOW, previous)
    return reset
