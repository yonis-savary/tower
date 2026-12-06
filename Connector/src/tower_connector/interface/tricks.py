"""The library of tricks : short animations, 4 seconds at most, the robot plays now and then while
nothing happens. Each trick is a function returning a new Timeline ; add one to TRICKS to have it
picked at random."""

from __future__ import annotations

import random

from .engine import Layer, Sprite, Timeline
from .face import (
    CLOSED, FACE_WIDTH, FACE_X, FACE_Y, HALF, OPEN, SMILE, SOFT, centered, eyes, face, frame, morph, pixels, scene,
)

RED = "\033[1;91m"
YELLOW = "\033[1;93m"
CYAN = "\033[1;38;5;45m"
GREEN = "\033[1;92m"

HEART = pixels("""
..XXX...XXX..
.XXXXX.XXXXX.
XXXXXXXXXXXXX
XXXXXXXXXXXXX
.XXXXXXXXXXX.
..XXXXXXXXX..
...XXXXXXX...
....XXXXX....
.....XXX.....
......X......
""", RED)

HEART_SMALL = pixels("""
..XX...XX..
.XXXX.XXXX.
.XXXXXXXXX.
.XXXXXXXXX.
..XXXXXXX..
...XXXXX...
....XXX....
.....X.....
""", RED)

HOUSE = pixels("""
......X..XX..
.....XXX.XX..
....XXXXXXX..
...XXXXXXX...
..XXXXXXXXX..
.XXXXXXXXXXX.
XXXXXXXXXXXXX
.XXXXXXXXXXX.
.XX..XXXXXXX.
.XX..XXXXXXX.
.XXXXXX...XX.
.XXXXXX...XX.
.XXXXXX...XX.
.XXXXXX...XX.
""", YELLOW)

TOWER = pixels("""
XX..XXX..XX
XX..XXX..XX
XXXXXXXXXXX
.XXXXXXXXX.
..XXXXXXX..
..XXX.XXX..
..XXX.XXX..
..XXXXXXX..
..XXXXXXX..
..XX...XX..
..XX...XX..
.XXX...XXX.
""", CYAN)

FLAGS = [
    pixels("""
.....XXX...
.....XX....
.....X.....
.....X.....
""", CYAN),
    pixels("""
.....XX....
.....XXX...
.....X.....
.....X.....
""", CYAN),
]

INVADERS = [
    pixels("""
..X.....X..
...X...X...
..XXXXXXX..
.XX.XXX.XX.
XXXXXXXXXXX
X.XXXXXXX.X
X.X.....X.X
...XX.XX...
""", GREEN),
    pixels("""
..X.....X..
X..X...X..X
X.XXXXXXX.X
XXX.XXX.XXX
XXXXXXXXXXX
.XXXXXXXXX.
..X.....X..
.X.......X.
""", GREEN),
]


def transformation(shape_frames: list[tuple[float, tuple[Layer, ...]]]) -> Timeline:
    """The face turns into a drawing, plays its frames, and turns back."""
    first, last = shape_frames[0][1], shape_frames[-1][1]
    frames = morph(face(), first)
    frames += [frame(duration, *layers) for duration, layers in shape_frames]
    frames += morph(last, face())
    return Timeline(frames + [scene(0.3)])


def heart() -> Timeline:
    """The head turns into a beating heart : lub-dub, three times."""
    big, small = (centered(HEART),), (centered(HEART_SMALL),)
    beat = [(0.12, big), (0.1, small), (0.14, big), (0.45, small)]
    return transformation([(0.2, small)] + beat * 3)


def house() -> Timeline:
    """The head turns into a house, smoke going up its chimney."""
    body = centered(HOUSE, dy=1)
    chimney = (body.x + 10, body.y - 1)
    puffs = [(0, 0, "o"), (1, -1, "o"), (1, -2, "°"), (2, -3, "·")]

    def smoke(step: int) -> tuple[Layer, ...]:
        layers = [body]
        for phase in (step, step - 2):
            if 0 <= phase < len(puffs):
                dx, dy, char = puffs[phase]
                layers.append(Layer(Sprite.of(char, SOFT), chimney[0] + dx, chimney[1] + dy))
        return tuple(layers)

    return transformation([(0.22, smoke(step % 6)) for step in range(12)])


def tower() -> Timeline:
    """The head turns into the Tower logo, a small medieval tower, its flag in the wind."""
    body = centered(TOWER, dy=1)
    return transformation([(0.28, (body, Layer(FLAGS[step % 2], body.x, body.y - 2))) for step in range(9)])


def invader() -> Timeline:
    """The robot turns into a space invader, marching from side to side."""
    march = [0, 1, 2, 3, 2, 1, 0, -1, -2, -3, -2, -1, 0]
    return transformation([(0.2, (centered(INVADERS[step % 2], dx=dx),)) for step, dx in enumerate(march)])


def nod() -> Timeline:
    """The robot nods in rhythm, smiling, notes going up on each side."""
    frames = []
    for beat in range(8):
        left = beat % 2 == 0
        note = Layer(Sprite.of("♪" if left else "♫", SOFT), FACE_X - 4 if left else FACE_X + FACE_WIDTH + 3, FACE_Y + 2 - (beat // 2) % 3)
        frames.append(frame(0.16, *face((0, 1), mouth=SMILE), note))
        frames.append(frame(0.24, *face(mouth=SMILE), note))
    return Timeline(frames + [scene(0.4)])


def wink() -> Timeline:
    """A wink of the right eye, with a smile."""
    return Timeline([
        scene(0.25),
        scene(0.05, eyes=eyes(OPEN, HALF)),
        scene(0.7, eyes=eyes(OPEN, CLOSED), mouth=SMILE),
        scene(0.05, eyes=eyes(OPEN, HALF), mouth=SMILE),
        scene(0.5, mouth=SMILE),
        scene(0.3),
    ])


TRICKS = {
    "nod": nod,
    "heart": heart,
    "house": house,
    "tower": tower,
    "wink": wink,
    "invader": invader,
}


def any_trick() -> Timeline:
    return random.choice(list(TRICKS.values()))()
