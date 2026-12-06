"""A tiny animation engine for the terminal.

- a Sprite is a block of text, its spaces are transparent ;
- a Layer places a sprite on the canvas ;
- an Animation says which layers to show as time goes by (Timeline, Shuffle) ;
- a StateMachine picks the animation from the signals it receives.

Nothing here knows about Tower nor about the terminal : the renderer gets a Canvas and paints it.
"""

from __future__ import annotations

import random
from dataclasses import dataclass, field
from typing import Callable, Protocol, Sequence


@dataclass(frozen=True)
class Sprite:
    lines: tuple[str, ...]
    style: str = ""

    @classmethod
    def of(cls, text: str, style: str = "") -> "Sprite":
        return cls(tuple(text.split("\n")), style)


@dataclass(frozen=True)
class Layer:
    sprite: Sprite
    x: int
    y: int


class Canvas:
    """A grid of (character, style) cells. Layers are drawn in order, the last one on top."""

    def __init__(self, width: int, height: int) -> None:
        self.width = width
        self.height = height
        self.cells = [[(" ", "")] * width for _ in range(height)]

    def draw(self, layers: Sequence[Layer]) -> "Canvas":
        for layer in layers:
            for row, line in enumerate(layer.sprite.lines):
                y = layer.y + row
                if not 0 <= y < self.height:
                    continue
                for column, char in enumerate(line):
                    x = layer.x + column
                    if char != " " and 0 <= x < self.width:
                        self.cells[y][x] = (char, layer.sprite.style)
        return self

    def rows(self, paint: Callable[[str, str], str]) -> list[str]:
        """One string per row, each run of cells of the same style painted at once."""
        rows = []
        for cells in self.cells:
            parts, run, style = [], "", None
            for char, cell_style in cells:
                if cell_style != style and run:
                    parts.append(paint(run, style or ""))
                    run = ""
                style = cell_style
                run += char
            parts.append(paint(run, style or ""))
            rows.append("".join(parts))
        return rows


class Animation(Protocol):
    def start(self) -> None: ...

    def update(self, dt: float) -> bool:
        """Moves the animation forward ; True once it is over (a looping one never is)."""

    def layers(self) -> Sequence[Layer]: ...


@dataclass(frozen=True)
class Frame:
    duration: float
    layers: tuple[Layer, ...]


class Timeline:
    """Frames played one after the other, each for its duration."""

    def __init__(self, frames: Sequence[Frame], loop: bool = False) -> None:
        if not frames:
            raise ValueError("a timeline needs at least one frame")
        self.frames = list(frames)
        self.loop = loop
        self.start()

    def start(self) -> None:
        self.index = 0
        self.elapsed = 0.0
        self.finished = False

    def update(self, dt: float) -> bool:
        self.elapsed += dt
        while not self.finished and self.elapsed >= self.frames[self.index].duration:
            self.elapsed -= self.frames[self.index].duration
            if self.index + 1 < len(self.frames):
                self.index += 1
            elif self.loop:
                self.index = 0
            else:
                self.finished = True
        return self.finished

    def layers(self) -> Sequence[Layer]:
        return self.frames[self.index].layers


Clip = Callable[[], Animation]


class Chain:
    """Animations played one after the other ; over when the last one is (never, if it loops)."""

    def __init__(self, *animations: Animation) -> None:
        self.animations = animations
        self.start()

    def start(self) -> None:
        self.index = 0
        self.animations[0].start()

    def update(self, dt: float) -> bool:
        if self.animations[self.index].update(dt):
            if self.index + 1 == len(self.animations):
                return True
            self.index += 1
            self.animations[self.index].start()
        return False

    def layers(self) -> Sequence[Layer]:
        return self.animations[self.index].layers()


class Shuffle:
    """Clips picked at random, never ending. Each clip is a factory, called every time it is picked :
    its durations and details can change from one time to the next, so the loop never looks the same."""

    def __init__(self, clips: Sequence[tuple[float, Clip]], first: Clip | None = None) -> None:
        self.clips = list(clips)
        self.first = first
        self.start()

    def start(self) -> None:
        self.play(self.first or self.pick)

    def pick(self) -> Animation:
        weights, factories = zip(*self.clips)
        return random.choices(factories, weights)[0]()

    def play(self, clip: Clip) -> None:
        """Cuts the current clip to play this one ; the random picks go on after it."""
        self.current = clip()
        self.current.start()

    def update(self, dt: float) -> bool:
        if self.current.update(dt):
            self.play(self.pick)
        return False

    def layers(self) -> Sequence[Layer]:
        return self.current.layers()


@dataclass
class State:
    animation: Clip
    label: str = ""
    # signal -> next state
    on: dict[str, str] = field(default_factory=dict)
    # next state once the animation is over, for one-shot states
    then: str | None = None
    # (seconds, next state) : left after that long without a signal leading to it again
    after: tuple[float, str] | None = None
    # a one-shot state plays to its end : the signals keep the last state asked for, entered after it
    hold: bool = False
    # a dead end : no signal leaves it, `anywhere` included
    final: bool = False


class StateMachine:
    """Each state plays its animation. A signal moves to another state : the one the current state
    gives for it, or else the one given `anywhere`. An unknown signal changes nothing ; a signal
    leading to the current state restarts its `after` timer. A final state is never left."""

    def __init__(self, states: dict[str, State], initial: str, anywhere: dict[str, str] | None = None) -> None:
        self.states = states
        self.anywhere = anywhere or {}
        self.state: State | None = None
        self.enter(initial)

    def enter(self, name: str) -> None:
        """Two states playing the same animation share it : going from one to the other keeps it
        running where it was, instead of starting it over."""
        previous = self.state
        self.name = name
        self.state = self.states[name]
        self.elapsed = 0.0
        self.pending: str | None = None
        if previous is not None and previous.animation is self.state.animation:
            return
        self.animation = self.state.animation()
        self.animation.start()
        self.finished = False

    def dispatch(self, signal: str) -> bool:
        if self.state.final:
            return False
        target = self.state.on.get(signal) or self.anywhere.get(signal)
        if target is None:
            return False
        if self.state.hold and not self.finished:
            self.pending = target
            return False
        if target == self.name:
            self.elapsed = 0.0
            return False
        self.enter(target)
        return True

    def update(self, dt: float) -> None:
        self.elapsed += dt
        if not self.finished and self.animation.update(dt):
            self.finished = True
            following = self.pending or self.state.then
            if following:
                self.enter(following)
                return
        if self.state.after and self.elapsed >= self.state.after[0]:
            self.enter(self.state.after[1])

    def layers(self) -> Sequence[Layer]:
        return self.animation.layers()
