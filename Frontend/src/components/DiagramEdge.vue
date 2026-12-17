<script setup lang="ts">
import { computed } from 'vue'
import { BaseEdge, EdgeLabelRenderer, Position, getSmoothStepPath, type EdgeProps, type GraphNode } from '@vue-flow/core'
import type { DiagramEdgeData } from '../utils/diagrams'

const props = defineProps<EdgeProps<DiagramEdgeData>>()

const OPPOSITES: Record<Position, Position> = {
  [Position.Right]: Position.Left,
  [Position.Left]: Position.Right,
  [Position.Top]: Position.Bottom,
  [Position.Bottom]: Position.Top,
}

const centerOf = (node: GraphNode) => ({
  x: node.computedPosition.x + node.dimensions.width / 2,
  y: node.computedPosition.y + node.dimensions.height / 2,
})

function sidePoint(node: GraphNode, side: Position) {
  const { x, y } = centerOf(node)
  const { width, height } = node.dimensions
  return {
    [Position.Right]: { x: x + width / 2, y },
    [Position.Left]: { x: x - width / 2, y },
    [Position.Top]: { x, y: y - height / 2 },
    [Position.Bottom]: { x, y: y + height / 2 },
  }[side]
}

// The stored document has no handles: a link leaves its nodes by the sides facing each other, wherever they are moved
const geometry = computed(() => {
  const { sourceNode, targetNode } = props
  const from = centerOf(sourceNode)
  const to = centerOf(targetNode)
  const dx = to.x - from.x
  const dy = to.y - from.y
  const verticalGap = Math.abs(dy) - (sourceNode.dimensions.height + targetNode.dimensions.height) / 2
  const sourcePosition = sourceNode.id === targetNode.id
    ? Position.Right
    : verticalGap > 0 ? (dy >= 0 ? Position.Bottom : Position.Top) : dx >= 0 ? Position.Right : Position.Left
  const targetPosition = sourceNode.id === targetNode.id ? Position.Top : OPPOSITES[sourcePosition]
  const source = sidePoint(sourceNode, sourcePosition)
  const target = sidePoint(targetNode, targetPosition)
  return { sourceX: source.x, sourceY: source.y, sourcePosition, targetX: target.x, targetY: target.y, targetPosition }
})

const path = computed(() => getSmoothStepPath({ ...geometry.value, borderRadius: 8 }))

// On a link entering a node from above or below, the label sits on the last stretch, so that the branches of a decision keep their labels apart
const labelAt = computed(() => {
  const [, centerX, centerY] = path.value
  const { targetX, targetY, targetPosition } = geometry.value
  if (targetPosition !== Position.Top && targetPosition !== Position.Bottom) return { x: centerX, y: centerY }
  return { x: targetX, y: (centerY + targetY) / 2 }
})

type Marker = 'arrow' | 'open-arrow' | 'triangle' | 'filled-diamond' | 'hollow-diamond'

// The whole of a composition or an aggregation is its `from`; a child points at its parent
const MARKERS: Record<DiagramEdgeData['type'], { start?: Marker; end?: Marker; dashed?: boolean }> = {
  arrow: { end: 'arrow' },
  association: {},
  composition: { start: 'filled-diamond' },
  aggregation: { start: 'hollow-diamond' },
  inheritance: { end: 'triangle' },
  realization: { end: 'triangle', dashed: true },
  dependency: { end: 'open-arrow', dashed: true },
}

const shape = computed(() => MARKERS[props.data?.type ?? 'arrow'])

// Each edge holds its own markers: an exported image copies the edge, not the rest of the page
const markerId = (end: 'start' | 'end') => `diagram-marker-${props.id}-${end}`
const markerUrl = (end: 'start' | 'end') => (shape.value[end] ? `url(#${markerId(end)})` : undefined)

const OFFSETS: Record<Position, { x: number; y: number }> = {
  [Position.Right]: { x: 16, y: -12 },
  [Position.Left]: { x: -16, y: -12 },
  [Position.Top]: { x: 14, y: -16 },
  [Position.Bottom]: { x: 14, y: 16 },
}

const cardinalityAt = (x: number, y: number, position: Position) => ({ transform: `translate(-50%, -50%) translate(${x + OFFSETS[position].x}px, ${y + OFFSETS[position].y}px)` })
</script>

<template>
  <defs>
    <marker
      v-for="end in (['start', 'end'] as const).filter((side) => shape[side])"
      :id="markerId(end)"
      :key="end"
      viewBox="0 0 20 20"
      refX="19"
      refY="10"
      markerWidth="14"
      markerHeight="14"
      markerUnits="userSpaceOnUse"
      orient="auto-start-reverse"
      :class="['diagram-marker', shape[end]]"
    >
      <path v-if="shape[end] === 'arrow'" d="M 1 3 L 19 10 L 1 17 z" />
      <path v-else-if="shape[end] === 'open-arrow'" d="M 2 3 L 19 10 L 2 17" />
      <path v-else-if="shape[end] === 'triangle'" d="M 1 2 L 19 10 L 1 18 z" />
      <path v-else d="M 1 10 L 10 4 L 19 10 L 10 16 z" />
    </marker>
  </defs>
  <BaseEdge
    :id="id"
    :path="path[0]"
    :marker-start="markerUrl('start')"
    :marker-end="markerUrl('end')"
    :class="['diagram-edge', { dashed: shape.dashed, selected }]"
    :interaction-width="20"
  />
  <EdgeLabelRenderer>
    <span
      v-if="data?.label"
      class="diagram-edge-label nodrag nopan"
      :style="{ transform: `translate(-50%, -50%) translate(${labelAt.x}px, ${labelAt.y}px)` }"
    >{{ data.label }}</span>
    <span v-if="data?.from_cardinality" class="diagram-edge-cardinality" :style="cardinalityAt(geometry.sourceX, geometry.sourceY, geometry.sourcePosition)">{{ data.from_cardinality }}</span>
    <span v-if="data?.to_cardinality" class="diagram-edge-cardinality" :style="cardinalityAt(geometry.targetX, geometry.targetY, geometry.targetPosition)">{{ data.to_cardinality }}</span>
  </EdgeLabelRenderer>
</template>

<style scoped>
.diagram-marker path {
  fill: var(--diagram-line);
  stroke: var(--diagram-line);
  stroke-width: 1.5;
  stroke-linejoin: round;
}

.diagram-marker.open-arrow path {
  fill: none;
}

.diagram-marker.triangle path,
.diagram-marker.hollow-diamond path {
  fill: var(--diagram-canvas);
}

:deep(.diagram-edge),
.diagram-edge {
  stroke: var(--diagram-line);
  stroke-width: 1.5;
}

.diagram-edge.dashed {
  stroke-dasharray: 6 4;
}

.diagram-edge.selected {
  stroke: var(--p-primary-color);
  stroke-width: 2.5;
}

.diagram-edge-label,
.diagram-edge-cardinality {
  position: absolute;
  padding: 0 0.25rem;
  color: var(--diagram-text);
  font-family: var(--diagram-font);
  font-size: 0.75rem;
  pointer-events: none;
  white-space: nowrap;
}

.diagram-edge-label {
  background: var(--diagram-canvas);
  border-radius: 3px;
}
</style>
