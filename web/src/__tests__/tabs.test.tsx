import { describe, expect, it } from 'vitest';
import { useState } from 'react';
import { fireEvent, render, screen } from '@testing-library/react';
import { GroupedTabs, Tabs, groupOf, groupedTabLabelId, tabKeyTarget, type TabGroup } from '../design-system';
import { projectTabGroups, type ProjectTabRights } from '../modules/projects/projectTabs';

const groups: TabGroup[] = [
  { key: 'a', label: 'Chung', items: [{ key: 'overview', label: 'Tổng quan' }, { key: 'members', label: 'Thành viên', count: 3 }] },
  { key: 'empty', label: 'Trống', items: [] },
  { key: 'b', label: 'Thi công', items: [{ key: 'field', label: 'Hiện trường' }, { key: 'diary', label: 'Nhật ký' }] },
  { key: 'c', label: 'Phê duyệt', items: [{ key: 'approval', label: 'Phê duyệt KH' }] },
];
function Host({ start = 'overview' }: { start?: string }) {
  const [v, setV] = useState(start);
  return <><GroupedTabs idPrefix="t" groups={groups} value={v} onChange={setV} /><p data-testid="v">{v}</p></>;
}

describe('tab helpers', () => {
  it('moves with arrows, Home and End', () => {
    expect(tabKeyTarget('ArrowRight', 2, 3)).toBe(0);
    expect(tabKeyTarget('ArrowLeft', 0, 3)).toBe(2);
    expect(tabKeyTarget('Home', 2, 3)).toBe(0);
    expect(tabKeyTarget('End', 0, 3)).toBe(2);
    expect(tabKeyTarget('a', 0, 3)).toBeNull();
    expect(tabKeyTarget('ArrowRight', 0, 0)).toBeNull();
  });
  it('finds the group of a tab, falling back to the first non-empty group', () => {
    expect(groupOf(groups, 'diary')?.key).toBe('b');
    expect(groupOf(groups, 'nope')?.key).toBe('a');
    expect(groupedTabLabelId(groups, 'diary', 't')).toBe('t-diary');
    expect(groupedTabLabelId(groups, 'approval', 't')).toBe('t-grp-c');
  });
});

describe('Tabs', () => {
  it('selects with the keyboard', () => {
    function H() { const [v, setV] = useState('x'); return <Tabs label="L" items={[{ key: 'x', label: 'X' }, { key: 'y', label: 'Y' }]} value={v} onChange={setV} />; }
    render(<H />);
    expect(screen.getByRole('tablist', { name: 'L' })).toBeInTheDocument();
    fireEvent.keyDown(screen.getByRole('tab', { name: 'X' }), { key: 'End' });
    expect(screen.getByRole('tab', { name: 'Y' })).toHaveAttribute('aria-selected', 'true');
  });
});

describe('GroupedTabs', () => {
  it('shows groups, hides empty ones, and lists the sections of the current group', () => {
    render(<Host />);
    expect(screen.getByRole('tab', { name: 'Chung' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.queryByRole('tab', { name: 'Trống' })).toBeNull();
    expect(screen.getByRole('tab', { name: /Thành viên/ })).toBeInTheDocument();
    expect(screen.queryByRole('tab', { name: 'Nhật ký' })).toBeNull();
  });
  it('opens the first section of a group, then remembers the last one used', () => {
    render(<Host />);
    fireEvent.click(screen.getByRole('tab', { name: 'Thi công' }));
    expect(screen.getByTestId('v')).toHaveTextContent('field');
    fireEvent.click(screen.getByRole('tab', { name: 'Nhật ký' }));
    fireEvent.click(screen.getByRole('tab', { name: 'Chung' }));
    fireEvent.click(screen.getByRole('tab', { name: /Thành viên/ }));
    fireEvent.click(screen.getByRole('tab', { name: 'Thi công' }));
    expect(screen.getByTestId('v')).toHaveTextContent('diary');
    fireEvent.click(screen.getByRole('tab', { name: 'Chung' }));
    expect(screen.getByTestId('v')).toHaveTextContent('members');
  });
  it('has no second row for a group with one section', () => {
    render(<Host start="approval" />);
    expect(screen.getByRole('tab', { name: 'Phê duyệt' })).toHaveAttribute('aria-selected', 'true');
    expect(screen.getAllByRole('tablist')).toHaveLength(1);
  });
});

describe('project tab groups', () => {
  const p = { members: [{ isActive: true }, { isActive: false }], links: { documents: 4 } } as never;
  const none: ProjectTabRights = { canIntel: false, canBoq: false, canRfq: false, canPur: false, canCtr: false, canLedger: false, canFinance: false,
    canProfit: false, canCashflow: false, canStock: false, canBim: false, canBmk: false, canEsg: false, canCpt: false, canTask: false };
  it('keeps only the sections the user may open', () => {
    const g = projectTabGroups(p, none);
    expect(g.filter(x => x.items.length).map(x => x.key)).toEqual(['general', 'site', 'more']);
    expect(g[0].items.find(t => t.key === 'members')?.count).toBe(1);
    expect(g[0].items.find(t => t.key === 'documents')?.count).toBe(4);
  });
  it('has every section once with all rights, no group above 6', () => {
    const all = Object.fromEntries(Object.keys(none).map(k => [k, true])) as ProjectTabRights;
    const keys = projectTabGroups(p, all).flatMap(x => x.items.map(t => t.key));
    expect(keys).toHaveLength(26);
    expect(new Set(keys).size).toBe(26);
    expect(keys).toContain('crews');
    expect(keys).toContain('lifecycle');
    expect(keys).toContain('tasks');
    expect(Math.max(...projectTabGroups(p, all).map(x => x.items.length))).toBeLessThanOrEqual(6);
  });
});
