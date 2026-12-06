"""What the robot is drawn with : the square, the face, pixel art and the morph between two drawings.

    ╭────────────────────────────────╮
    │                                │
    │           ██      ██           │
    │           ██      ██           │
    │           ██      ██           │
    │                                │
    │             ▀▀▀▀▀▀             │
    │                                │
    ╰────────────────────────────────╯
"""

from __future__ import annotations

from typing import Sequence

from .engine import Frame, Layer, Sprite

WIDTH, HEIGHT = 34, 15  # border included: about a square, a cell being twice as high as wide

BLUE = "\033[38;5;39m"
WHITE = "\033[1;97m"
SOFT = "\033[38;5;250m"

BOX = Layer(Sprite.of("\n".join(["╭" + "─" * (WIDTH - 2) + "╮"] + ["│" + " " * (WIDTH - 2) + "│"] * (HEIGHT - 2) + ["╰" + "─" * (WIDTH - 2) + "╯"]), BLUE), 0, 0)


def pixels(art: str, style: str = WHITE) -> Sprite:
    """Pixel art, X for a lit pixel : each cell shows two pixels on top of each other with half blocks,
    so the pixels are about square."""
    rows = [row for row in art.strip("\n").split("\n")]
    width = max(map(len, rows))
    rows = [row.strip().ljust(width, ".") for row in rows]
    if len(rows) % 2:
        rows.append("." * width)
    halves = {(True, True): "█", (True, False): "▀", (False, True): "▄", (False, False): " "}
    return Sprite(tuple("".join(halves[top == "X", bottom == "X"] for top, bottom in zip(rows[index], rows[index + 1])) for index in range(0, len(rows), 2)), style)


def width(sprite: Sprite) -> int:
    return max(map(len, sprite.lines))


def centered(sprite: Sprite, dx: int = 0, dy: int = 0) -> Layer:
    return Layer(sprite, (WIDTH - width(sprite)) // 2 + dx, (HEIGHT - len(sprite.lines)) // 2 + dy)


# ---------------------------------------------------------------------------------------------- face

EYE_GAP = 6


def eyes(left: Sequence[str], right: Sequence[str] | None = None) -> Sprite:
    """Both eyes from the rows of each, two cells wide ; spaces are transparent."""
    right = left if right is None else right
    return Sprite(tuple(a + " " * EYE_GAP + b for a, b in zip(left, right)), WHITE)


OPEN = ("██", "██", "██")
HALF = ("  ", "██", "  ")
CLOSED = ("  ", "▄▄", "  ")

EYES_OPEN = eyes(OPEN)
EYES_HALF = eyes(HALF)
EYES_CLOSED = eyes(CLOSED)

# Knocked out : a cross for each eye, wider than an open eye and centred on it
KO = ("▀▄ ▄▀", "  █  ", "▄▀ ▀▄")
EYES_KO = Sprite(tuple(row + " " * (EYE_GAP - 2) + row for row in KO), WHITE)
EYES_KO_X = -2

# A grimace : eyes squeezed into > <, teeth clenched
EYES_SQUEEZED = Sprite(tuple(a + " " * (EYE_GAP - 2) + b for a, b in zip(("▀▄ ", "  █", "▄▀ "), (" ▄▀", "█  ", " ▀▄"))), WHITE)
TEETH = Sprite.of("█▀█▀▀█▀█", WHITE)
TEETH_X = -1

MOUTH = Sprite.of("▀▀▀▀▀▀", WHITE)
SMILE = Sprite.of("▀▄▄▄▄▀", WHITE)
SMALL_MOUTH = Sprite.of("  ▄▄  ", WHITE)
YAWN = Sprite.of(" ▄██▄ \n ▀██▀ ", WHITE)
WAVY = [Sprite.of("▄▀▄▀▄▀", WHITE), Sprite.of("▀▄▀▄▀▄", WHITE)]

FACE_WIDTH = 2 + EYE_GAP + 2
MOUTH_X = (FACE_WIDTH - 6) // 2
MOUTH_Y = 4  # one blank row under the eyes

# Where the face sits when it looks straight ahead
FACE_X = (WIDTH - FACE_WIDTH) // 2
FACE_Y = (HEIGHT - 5) // 2


def face(at: tuple[int, int] = (0, 0), mouth_at: tuple[int, int] | None = None, eyes: Sprite = EYES_OPEN, mouth: Sprite = MOUTH) -> tuple[Layer, ...]:
    """The face, the eyes and the mouth moved from their resting place."""
    mouth_at = at if mouth_at is None else mouth_at
    mouth_at = (mouth_at[0] + (TEETH_X if mouth is TEETH else 0), mouth_at[1])
    shift = EYES_KO_X if eyes is EYES_KO else 0
    return (
        Layer(eyes, FACE_X + at[0] + shift, FACE_Y + at[1]),
        Layer(mouth, FACE_X + MOUTH_X + mouth_at[0], FACE_Y + MOUTH_Y + mouth_at[1]),
    )


def frame(duration: float, *content: Layer) -> Frame:
    """A frame of the robot : the square, and what is inside."""
    return Frame(duration, (BOX, *content))


def scene(duration: float, **face_options) -> Frame:
    return frame(duration, *face(**face_options))


# --------------------------------------------------------------------------------------------- morph

def dissolved(content: Sequence[Layer], shade: str) -> tuple[Layer, ...]:
    return tuple(Layer(Sprite(tuple("".join(shade if char != " " else " " for char in line) for line in layer.sprite.lines), layer.sprite.style), layer.x, layer.y) for layer in content)


def morph(before: Sequence[Layer], after: Sequence[Layer], step: float = 0.05) -> list[Frame]:
    """The first drawing dissolves, the second one condenses : ▓ ▒ ░ out, then ░ ▒ ▓ in."""
    out = [frame(step, *dissolved(before, shade)) for shade in "▓▒░"]
    into = [frame(step, *dissolved(after, shade)) for shade in "░▒▓"]
    return out + [frame(step)] + into
