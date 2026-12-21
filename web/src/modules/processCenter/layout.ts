import { MarkerType, type Edge, type Node } from '@xyflow/react';
import type { DocumentTraceResult, ProcessModuleView, ProcessStepSummary, TraceNode } from '../../types/processCenter';

/** Business Process Center helpers: URLs, list links, and the read-only diagram layouts (levels 2 and 4). */

export const COL_W = 250;
export const ROW_H = 150;

export function processCenterUrl(module?: string | null, projectId?: number | null, step?: string | null): string {
  const sp = new URLSearchParams();
  if (projectId) sp.set('projectId', String(projectId));
  if (step) sp.set('step', step);
  const qs = sp.toString();
  return `/process-center${module ? `/${encodeURIComponent(module)}` : ''}${qs ? `?${qs}` : ''}`;
}

export const traceUrl = (docType: string, id: number) => `/process-center/trace/${encodeURIComponent(docType)}/${id}`;

/** The step's document list, filtered by the project when the list is per project or takes a project filter; null = needs a project first. */
export function stepListLink(step: { listRoute: string | null; projectFiltered: boolean }, projectId?: number | null): string | null {
  if (!step.listRoute) return null;
  if (step.listRoute.includes('{projectId}')) return projectId ? step.listRoute.replace('{projectId}', String(projectId)) : null;
  if (!projectId || !step.projectFiltered) return step.listRoute;
  return step.listRoute + (step.listRoute.includes('?') ? '&' : '?') + `projectId=${projectId}`;
}

export type StepNodeData = { step: ProcessStepSummary; selected: boolean };
export type StepNode = Node<StepNodeData, 'step'>;

export function stepNodes(view: ProcessModuleView, selected?: string | null): StepNode[] {
  return view.steps.map(s => ({
    id: s.key, type: 'step', position: { x: s.col * COL_W, y: s.row * ROW_H }, data: { step: s, selected: s.key === selected },
    draggable: false, connectable: false, selectable: true,
  }));
}

export function stepEdges(view: ProcessModuleView): Edge[] {
  return view.edges.map(e => ({
    id: `${e.from}->${e.to}`, source: e.from, target: e.to, label: e.label ?? undefined, type: 'smoothstep',
    markerEnd: { type: MarkerType.ArrowClosed }, focusable: false,
  }));
}

export type TraceNodeData = { node: TraceNode };
export type TraceFlowNode = Node<TraceNodeData, 'doc'>;

/** Documents in columns by distance from the start document (upstream on the left), stacked in each column. */
export function traceNodes(t: DocumentTraceResult): TraceFlowNode[] {
  const depths = [...new Set(t.nodes.map(n => n.depth))].sort((a, b) => a - b);
  const min = depths[0] ?? 0;
  const rows = new Map<number, number>();
  return t.nodes.map(n => {
    const row = rows.get(n.depth) ?? 0;
    rows.set(n.depth, row + 1);
    return { id: n.key, type: 'doc', position: { x: (n.depth - min) * (COL_W + 30), y: row * 120 }, data: { node: n }, draggable: false, connectable: false };
  });
}

export function traceEdges(t: DocumentTraceResult): Edge[] {
  return t.edges.map(e => ({
    id: `${e.from}->${e.to}`, source: e.from, target: e.to, label: e.label ?? undefined, type: 'smoothstep', markerEnd: { type: MarkerType.ArrowClosed }, focusable: false,
  }));
}

/** Pending documents of a step (those still waiting for someone). */
export const pendingOf = (s: ProcessStepSummary) => s.pendingTotal ?? 0;
