"""The interface : the robot on the left, the log in a window on the right.

The screen runs in the main thread at a fixed frame rate and never waits for the connector. The
connector runs in a background thread, its own asyncio loop, and only talks to the screen through the
Bus : its signals move the robot from state to state, and what it prints becomes the log.
"""

from __future__ import annotations

import asyncio
import collections
import os
import queue
import random
import re
import shutil
import sys
import textwrap
import threading
import time
import typing

from . import robot
from .engine import Canvas, StateMachine

FPS = 30
GAP = 3
LOG_WIDTH = 72
LOG_LINES = 500

RESET = "\033[0m"
DIM = "\033[2m"
BOLD = "\033[1m"
LOG_BORDER = "\033[38;5;240m"
LOG_STYLES = {"->": "\033[34m", "<-": "\033[38;5;208m"}
STATE_STYLES = {
    "connecting": "\033[36m", "idle": "\033[32m", "busy": "\033[33m", "offline": "\033[31m", "recovering": "\033[36m",
    "falling_asleep": "\033[35m", "sleeping": "\033[35m", "waking": "\033[36m", "fatal": "\033[1;31m",
}
ANSI = re.compile(r"\033\[[0-9;?]*[A-Za-z]")


# ----------------------------------------------------------------------------------- background

class Signal(typing.NamedTuple):
    kind: str  # a state signal (connecting, connected, event, busy, idle, offline, fatal), log, or workspace
    text: str = ""


class Bus:
    """Thread-safe : the connector posts, the screen drains once per frame without ever waiting."""

    def __init__(self) -> None:
        self.queue: queue.SimpleQueue[Signal] = queue.SimpleQueue()

    def post(self, kind: str, text: str = "") -> None:
        self.queue.put(Signal(kind, text))

    def drain(self) -> list[Signal]:
        signals = []
        while True:
            try:
                signals.append(self.queue.get_nowait())
            except queue.Empty:
                return signals


class LogStream:
    """Stands for the output of the connector : each line it prints goes to the log window."""

    def __init__(self, bus: Bus) -> None:
        self.bus = bus
        self.buffer = ""

    def write(self, text: str) -> int:
        self.buffer += text
        *lines, self.buffer = self.buffer.split("\n")
        for line in lines:
            # The output of a handler can hold colors and tabs : they would break the window
            line = ANSI.sub("", line).expandtabs(4).rstrip()
            if line:
                self.bus.post("log", line)
        return len(text)

    def flush(self) -> None:
        pass

    def isatty(self) -> bool:
        return False


class Background(threading.Thread):
    """Runs a coroutine in its own loop. A Fatal ends it with the `fatal` signal ; stop() cancels it."""

    def __init__(self, bus: Bus, work: typing.Callable[[], typing.Awaitable[None]], fatal: type[Exception]) -> None:
        super().__init__(name="tower-connector", daemon=True)
        self.bus = bus
        self.work = work
        self.fatal = fatal
        self.loop: asyncio.AbstractEventLoop | None = None
        self.task: asyncio.Task | None = None

    def run(self) -> None:
        try:
            asyncio.run(self.main())
        except asyncio.CancelledError:
            pass
        except self.fatal as error:
            self.bus.post("fatal", str(error))
        except Exception as error:  # noqa: BLE001 : shown on the screen, which stays up
            self.bus.post("fatal", f"{type(error).__name__}: {error}")

    async def main(self) -> None:
        self.loop = asyncio.get_running_loop()
        self.task = asyncio.current_task()
        await self.work()

    def stop(self) -> None:
        if self.loop is not None and self.task is not None:
            self.loop.call_soon_threadsafe(self.task.cancel)
        self.join(timeout=2)


EVENTS = ["task.created", "task.moved", "deploy.run", "probe.hit", "backup.run", "pull_request.merged"]


async def simulate(bus: Bus) -> None:
    """--demo : a fake Tower, to see the interface and work on the animations without connecting."""
    delivery = 100
    while True:
        bus.post("connecting", "connecting to wss://tower.example/connector")
        await asyncio.sleep(random.uniform(1, 2.5))
        bus.post("connected", "-> Connected to Tower, connection 5f0c…")
        bus.post("workspace", "Demo")

        while True:
            await asyncio.sleep(random.uniform(3, 9))
            if random.random() < 0.1:
                bus.post("offline", "connection closed, retrying in 1s")
                for attempt in range(random.randint(1, 3)):
                    await asyncio.sleep(1.5)
                    bus.post("connecting")
                    await asyncio.sleep(0.5)
                    bus.post("offline", f"[Errno 111] Connect call failed, retrying in {2 ** (attempt + 1)}s")
                    await asyncio.sleep(2 ** (attempt + 1))
                break

            delivery += 1
            event = random.choice(EVENTS)
            bus.post("event", f'-> {event} #{delivery} {{"title": "…"}}')
            bus.post("busy")
            await asyncio.sleep(random.uniform(0.4, 2.5))
            if random.random() < 0.2:
                bus.post("log", f"<- {event} #{delivery} failed exit 1")
                bus.post("log", "   something went wrong")
            else:
                bus.post("log", f"<- {event} #{delivery} succeeded exit 0")
            bus.post("idle")


# --------------------------------------------------------------------------------------- screen

class Terminal:
    """Alternate screen, hidden cursor, keys read without echo nor Enter. Restored on exit."""

    def __init__(self, color: bool) -> None:
        self.color = color
        self.previous: str | None = None
        self.saved = None

    def __enter__(self) -> "Terminal":
        if os.name == "nt":
            os.system("")  # Turns on the ANSI sequences of the Windows console
        else:
            import termios
            import tty

            self.saved = termios.tcgetattr(sys.stdin)
            tty.setcbreak(sys.stdin)
        sys.stdout.write("\033[?1049h\033[?25l")
        sys.stdout.flush()
        return self

    def __exit__(self, *exception) -> None:
        sys.stdout.write("\033[?25h\033[?1049l")
        sys.stdout.flush()
        if self.saved is not None:
            import termios

            termios.tcsetattr(sys.stdin, termios.TCSADRAIN, self.saved)

    def paint(self, text: str, style: str) -> str:
        return f"{style}{text}{RESET}" if self.color and style else text

    def key(self, timeout: float) -> str | None:
        """Waits at most `timeout` for a key : it is also the pause between two frames."""
        timeout = max(timeout, 0)
        if os.name == "nt":
            import msvcrt

            end = time.monotonic() + timeout
            while True:
                if msvcrt.kbhit():
                    return msvcrt.getwch()
                if time.monotonic() >= end:
                    return None
                time.sleep(0.01)

        import select

        ready, _, _ = select.select([sys.stdin], [], [], timeout)
        return sys.stdin.read(1) if ready else None

    def render(self, rows: list[str]) -> None:
        """Rewrites the screen from the top, only when it changed : no flicker."""
        frame = "\033[H" + "".join(f"{row}\033[K\r\n" for row in rows) + "\033[J"
        if frame != self.previous:
            sys.stdout.write(frame)
            sys.stdout.flush()
            self.previous = frame


def log_window(terminal: Terminal, log: typing.Iterable[str], width: int, height: int, workspace: str = "") -> list[str]:
    """A framed window of fixed size : long lines wrap, and once it is full the oldest lines go up
    and out, the last one always on the bottom row."""
    inner = width - 4
    wrapped = []
    for line in log:
        style = LOG_STYLES.get(line[:2], DIM)
        wrapped += [(chunk, style) for chunk in textwrap.wrap(line, inner, subsequent_indent="   ") or [""]]
    shown = wrapped[-(height - 2):]
    shown = [("", "")] * (height - 2 - len(shown)) + shown

    title = f" Tower connector - {workspace} " if workspace else " Tower connector "
    title = title if len(title) <= width - 4 else title[: width - 6] + "… "
    border = lambda text: terminal.paint(text, LOG_BORDER)  # noqa: E731
    rows = [border("╭─") + terminal.paint(title, BOLD) + border("─" * (width - 3 - len(title)) + "╮")]
    rows += [border("│ ") + terminal.paint(text.ljust(inner), style) + border(" │") for text, style in shown]
    rows.append(border("╰" + "─" * (width - 2) + "╯"))
    return rows


def compose(terminal: Terminal, machine: StateMachine, log: typing.Iterable[str], size: os.terminal_size, workspace: str = "") -> list[str]:
    left = Canvas(robot.WIDTH, robot.HEIGHT).draw(machine.layers()).rows(terminal.paint)
    left += ["", " " + terminal.paint("●", STATE_STYLES.get(machine.name, "")) + " " + terminal.paint(machine.name, BOLD) + "  " + terminal.paint(machine.state.label, DIM)]

    # The window keeps its size ; it only shrinks when the terminal is too narrow for it
    width = min(LOG_WIDTH, size.columns - robot.WIDTH - GAP)
    right = log_window(terminal, log, width, robot.HEIGHT, workspace) if width >= 20 else []

    rows = []
    for index in range(max(len(left), len(right))):
        cell = left[index] if index < len(left) else ""
        padding = " " * max(robot.WIDTH + GAP - len(ANSI.sub("", cell)), 0)
        rows.append(cell + padding + (right[index] if index < len(right) else ""))
    return rows[: size.lines]


def play(bus: Bus, color: bool, debug: bool) -> int:
    """The screen loop, until q or Ctrl+C. 1 once the connector stopped (fatal), 0 otherwise."""
    machine = robot.machine()
    log: collections.deque[str] = collections.deque(maxlen=LOG_LINES)
    workspace = ""

    try:
        with Terminal(color) as terminal:
            last = time.monotonic()
            while True:
                for signal in bus.drain():
                    if signal.kind == "workspace":
                        workspace = signal.text
                        continue
                    machine.dispatch(signal.kind)
                    if signal.text:
                        log.append(signal.text)

                now = time.monotonic()
                machine.update(now - last)
                last = now
                terminal.render(compose(terminal, machine, log, shutil.get_terminal_size(), workspace))

                key = terminal.key(1 / FPS - (time.monotonic() - now))
                if key in ("q", "Q"):
                    break
                if key:
                    robot.keys(machine, key, debug)
    except KeyboardInterrupt:
        pass
    return 1 if machine.name == "fatal" else 0


# -------------------------------------------------------------------------------------- entries

def connect(config: dict, handler, handler_timeout: float, max_jobs: int, color: bool) -> int:
    """The connector, behind the interface."""
    from ..core import Connector, Console, Fatal, run

    bus = Bus()
    stream = LogStream(bus)

    async def work() -> None:
        connector = Connector(handler, handler_timeout, max_jobs, Console(False, stream), signal=bus.post)
        await run(connector, config)

    # The connector also writes on the error output (retries, reloaded handlers) : not on the screen
    stderr, sys.stderr = sys.stderr, stream
    background = Background(bus, work, Fatal)
    background.start()
    try:
        return play(bus, color, debug=False)
    finally:
        background.stop()
        sys.stderr = stderr


def demo(color: bool) -> int:
    """--demo : the interface over a simulated Tower, with the keys to try every animation."""
    if not (sys.stdin.isatty() and sys.stdout.isatty()):
        print("--demo needs a terminal", file=sys.stderr)
        return 1

    bus = Bus()
    background = Background(bus, lambda: simulate(bus), Exception)
    background.start()
    try:
        return play(bus, color, debug=True)
    finally:
        background.stop()
