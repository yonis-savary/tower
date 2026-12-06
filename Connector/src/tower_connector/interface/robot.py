"""The robot : its idle life, its sleep, and the states of the connector it goes through.

    connecting ──connected──▶ idle ──30 min without event──▶ falling_asleep ──▶ sleeping
                               ▲                                                    │
                               └──────────────── waking ◀────────event──────────────┘
    any state ──offline──▶ offline (knocked out) ──connected──▶ recovering ──▶ idle
    busy can be reached from anywhere ; fatal too, and it is never left (the connector stopped).
"""

from __future__ import annotations

import math
import random

from . import tricks
from .engine import Chain, Layer, Shuffle, Sprite, State, StateMachine, Timeline
from .face import EYES_CLOSED, EYES_HALF, EYES_KO, EYES_SQUEEZED, TEETH, WAVY, FACE_WIDTH, FACE_X, FACE_Y, HEIGHT, SMALL_MOUTH, SMILE, SOFT, WIDTH, YAWN, face, frame, scene

__all__ = ["WIDTH", "HEIGHT", "machine"]

SLEEP_AFTER = 30 * 60
# Odds that the next idle clip is a trick : about one every 30 seconds
TRICK_WEIGHT = 0.8


# ------------------------------------------------------------------------------------------ idle

def rest(minimum: float = 1.5, maximum: float = 4.0) -> Timeline:
    return Timeline([scene(random.uniform(minimum, maximum))])


def blink(times: int = 1, at: tuple[int, int] = (0, 0)) -> list:
    frames = []
    for _ in range(times):
        frames += [scene(0.04, at=at, eyes=EYES_HALF), scene(0.09, at=at, eyes=EYES_CLOSED), scene(0.04, at=at, eyes=EYES_HALF), scene(0.14, at=at)]
    return frames


def blinking(times: int = 1) -> Timeline:
    return Timeline(blink(times) + [scene(random.uniform(0.6, 1.5))])


def smiling() -> Timeline:
    return Timeline([scene(random.uniform(1.2, 2.5), mouth=SMILE)] + blink(1) + [scene(0.4)])


def look(dx: int, dy: int = 0) -> Timeline:
    """The eyes go first, the mouth follows one column behind : the head turns instead of sliding.
    Up and down, both move together, the mouth would otherwise run into the eyes."""
    steps = max(abs(dx), abs(dy))
    path = [(round(dx * step / steps), round(dy * step / steps)) for step in range(steps + 1)]

    def lagging(at: tuple[int, int], before: tuple[int, int]):
        return scene(0.035, at=at, mouth_at=(before[0], at[1]))

    going = [lagging(path[step], path[step - 1]) for step in range(1, len(path))]
    there = path[-1]
    hold = random.uniform(0.8, 2.2)
    if random.random() < 0.35:
        staying = [scene(hold / 2, at=there)] + blink(1, there) + [scene(hold / 2, at=there)]
    else:
        staying = [scene(hold, at=there)]
    back = [lagging(path[step - 1], path[step]) for step in range(len(path) - 1, 0, -1)]

    return Timeline(going + staying + back + [scene(0.035)])


BASICS = [
    (5.0, rest),
    (3.0, blinking),
    (1.0, lambda: blinking(2)),
    (0.8, smiling),
    (1.5, lambda: look(-7)),
    (1.5, lambda: look(7)),
    (0.8, lambda: look(0, -2)),
    (0.6, lambda: look(-6, -2)),
    (0.6, lambda: look(6, 2)),
]


def idle() -> Shuffle:
    each = TRICK_WEIGHT / len(tricks.TRICKS)
    return Shuffle(BASICS + [(each, trick) for trick in tricks.TRICKS.values()], first=rest)


# ----------------------------------------------------------------------------------------- sleep

ASLEEP = (0, 1)  # the head drops a little


def falling_asleep() -> Timeline:
    """A yawn, the eyes get heavy, the head drops."""
    return Timeline([
        scene(0.4, eyes=EYES_HALF),
        scene(0.15, eyes=EYES_CLOSED),
        scene(1.0, eyes=EYES_CLOSED, mouth=YAWN),
        scene(0.5, eyes=EYES_HALF),
        scene(0.4, eyes=EYES_CLOSED),
        scene(0.3, eyes=EYES_HALF),
        scene(0.6, at=ASLEEP, eyes=EYES_CLOSED, mouth=SMALL_MOUTH),
    ])


def sleeping() -> Timeline:
    """Z going up from the side of the head, the mouth breathing slowly."""
    start = (FACE_X + FACE_WIDTH + 1, FACE_Y + 1)
    path = [(0, 0, "z"), (1, -1, "z"), (2, -2, "Z"), (3, -3, "Z"), (4, -4, "Z")]
    period = len(path) + 1

    frames = []
    for step in range(period * 2):
        layers = list(face(ASLEEP, eyes=EYES_CLOSED, mouth=SMALL_MOUTH if step < period else Sprite.of(" ▄▄▄▄ ", SMALL_MOUTH.style)))
        for phase in (step % period, (step + 3) % period):
            if phase < len(path):
                dx, dy, char = path[phase]
                layers.append(Layer(Sprite.of(char, SOFT), start[0] + dx, start[1] + dy))
        frames.append(frame(0.4, *layers))
    return Timeline(frames, loop=True)


def waking() -> Timeline:
    """The eyes open, the head jumps : what was that?"""
    return Timeline([
        scene(0.25, at=ASLEEP, eyes=EYES_CLOSED, mouth=SMALL_MOUTH),
        scene(0.1, eyes=EYES_HALF),
        scene(0.35, at=(0, -1)),
        scene(0.15),
    ] + blink(2) + [scene(0.2)])


# --------------------------------------------------------------------------------- knocked out

STAR = "\033[1;93m"


def bonk() -> Timeline:
    """The connection drops : the head is knocked up, eyes wide, then falls back knocked out."""
    return Timeline([
        scene(0.12, at=(0, -1), eyes=EYES_HALF),
        scene(0.25, at=(0, -2)),
        scene(0.1, at=(0, -1), eyes=EYES_KO, mouth=WAVY[0]),
    ])


def dizzy() -> Timeline:
    """Eyes in crosses, a wavy mouth, the head wobbling, three stars going round above it."""
    count = 16
    wobble = [0, 0, 1, 1, 1, 0, 0, -1, -1, -1, 0, 0, 1, 1, 0, -1]
    center = (FACE_X + FACE_WIDTH // 2, FACE_Y - 2)

    frames = []
    for step in range(count):
        layers = list(face((wobble[step], 0), eyes=EYES_KO, mouth=WAVY[step // 2 % 2]))
        for star in range(3):
            angle = 2 * math.pi * (step / count + star / 3)
            front = math.sin(angle) > 0
            x = center[0] + wobble[step] + round(8 * math.cos(angle))
            y = center[1] + round(1.2 * math.sin(angle))
            layers.append(Layer(Sprite.of("✦" if front else "·", STAR if front else SOFT), x, y))
        frames.append(frame(0.12, *layers))
    return Timeline(frames, loop=True)


def knocked_out() -> Chain:
    return Chain(bonk(), dizzy())


def recovering() -> Timeline:
    """The connection is back : the robot shakes its head and comes to."""
    shake = [-2, 2, -2, 2, -1, 1, 0]
    return Timeline(
        [scene(0.06, at=(dx, 0), eyes=EYES_HALF) for dx in shake]
        + [scene(0.2, eyes=EYES_CLOSED), scene(0.08, eyes=EYES_HALF), scene(0.3)]
        + blink(1) + [scene(0.3)]
    )


# --------------------------------------------------------------------------------------- stopped

def grimace() -> Timeline:
    """Refused by Tower, the connector stopped : a grimace, and nothing moves any more."""
    return Timeline([scene(1.0, eyes=EYES_SQUEEZED, mouth=TEETH)])


# ---------------------------------------------------------------------------------------- states

def machine(sleep_after: float = SLEEP_AFTER) -> StateMachine:
    """The background signals carry the name of the state they lead to. `event` is posted for each
    event Tower sends : it keeps the robot awake, and wakes it up."""
    states = {
        "connecting": State(idle, "connecting to Tower…"),
        "idle": State(idle, "waiting for events", on={"event": "idle"}, after=(sleep_after, "falling_asleep")),
        "busy": State(idle, "running a handler"),
        # Retrying keeps it knocked out ; it comes to once connected again
        "offline": State(knocked_out, "connection lost, retrying", on={"connecting": "offline", "connected": "recovering"}),
        "recovering": State(recovering, "connection is back", then="idle", hold=True),
        # The connector stopped : nothing can happen any more
        "fatal": State(grimace, "connector stopped · q to quit", final=True),
        "falling_asleep": State(falling_asleep, "getting sleepy…", on={"event": "idle"}, then="sleeping"),
        # Reconnecting does not wake it up : an event does
        "sleeping": State(sleeping, "no event for a while", on={"event": "waking", "connected": "sleeping", "connecting": "sleeping", "idle": "sleeping"}),
        "waking": State(waking, "an event!", then="idle", hold=True),
    }
    return StateMachine(states, "connecting", anywhere={"connecting": "connecting", "connected": "idle", "idle": "idle", "busy": "busy", "offline": "offline", "fatal": "fatal"})


def keys(machine: StateMachine, key: str, debug: bool = False) -> bool:
    """1-6 plays a trick. With debug (--demo), keys fake what the connector does : s to fall asleep,
    e for an event, o to lose the connection, c to get it back and f to be refused for good."""
    if machine.state.final:
        return False
    names = list(tricks.TRICKS)
    if key.isdigit() and 1 <= int(key) <= len(names):
        if isinstance(machine.animation, Shuffle):
            machine.animation.play(tricks.TRICKS[names[int(key) - 1]])
        return True
    if not debug:
        return False
    if key == "s":
        machine.enter("falling_asleep")
        return True
    signal = {"e": "event", "o": "offline", "c": "connected", "f": "fatal"}.get(key)
    return signal is not None and machine.dispatch(signal)
