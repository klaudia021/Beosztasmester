import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { RosterVersionService } from '../roster-version.service';
import type { RosterDiff } from '../roster-version.service';
import type { RosterVersionSummary } from '../solver-run.service';
import { VersionCompare } from './version-compare';

const versions: RosterVersionSummary[] = [
  {
    id: 'v2',
    horizonId: 'h1',
    versionNumber: 2,
    status: 'DRAFT',
    createdAt: '2026-03-02T10:00:00Z',
    createdBy: 'Planner',
    objectiveValue: 20,
    source: 'manual',
    allowedTransitions: ['PENDING_APPROVAL']
  },
  {
    id: 'v1',
    horizonId: 'h1',
    versionNumber: 1,
    status: 'PUBLISHED',
    createdAt: '2026-03-01T10:00:00Z',
    createdBy: 'Solver',
    objectiveValue: 30,
    source: 'solver',
    allowedTransitions: ['ARCHIVED']
  }
];

const diff: RosterDiff = {
  versionAId: 'v1',
  versionBId: 'v2',
  summary: {
    added: 1,
    removed: 1,
    modified: 1,
    unchanged: 2,
    totalChanges: 3,
    totalCells: 5,
    versionACells: 3,
    versionBCells: 3
  },
  changes: [
    {
      employeeId: 'emp-1',
      employeeName: 'Anna',
      date: '2026-03-02T00:00:00',
      before: 'D',
      after: 'A',
      changeType: 'Modified'
    },
    {
      employeeId: 'emp-2',
      employeeName: 'Bence',
      date: '2026-03-01T00:00:00',
      before: 'D',
      after: null,
      changeType: 'Removed'
    },
    {
      employeeId: 'emp-2',
      employeeName: 'Bence',
      date: '2026-03-02T00:00:00',
      before: null,
      after: 'N',
      changeType: 'Added'
    }
  ]
};

describe('VersionCompare', () => {
  let compareVersions: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    compareVersions = vi.fn(() => of(diff));
    await TestBed.configureTestingModule({
      imports: [VersionCompare],
      providers: [
        {
          provide: RosterVersionService,
          useValue: { compareVersions }
        }
      ]
    }).compileComponents();
  });

  function createCompare() {
    const fixture = TestBed.createComponent(VersionCompare);
    fixture.componentRef.setInput('versions', versions);
    fixture.componentRef.setInput('versionAId', 'v1');
    fixture.componentRef.setInput('versionBId', 'v2');
    fixture.detectChanges();
    return { fixture, component: fixture.componentInstance };
  }

  it('renders the diff grid with highlighted before -> after cells', () => {
    const { fixture, component } = createCompare();

    expect(compareVersions).toHaveBeenCalledWith('v1', 'v2');
    expect(component.gridDates()).toEqual(['2026-03-01', '2026-03-02']);
    expect(component.gridRows().map(row => row.employeeName)).toEqual(['Anna', 'Bence']);

    const element = fixture.nativeElement as HTMLElement;
    const modified = element.querySelector('.diff-modified') as HTMLElement;
    const removed = element.querySelector('.diff-removed') as HTMLElement;
    const added = element.querySelector('.diff-added') as HTMLElement;
    expect(modified).toBeTruthy();
    expect(removed).toBeTruthy();
    expect(added).toBeTruthy();
    expect(modified.textContent?.replace(/\s+/g, '')).toBe('D→A');
    expect(removed.textContent?.replace(/\s+/g, '')).toBe('D→—');
    expect(added.textContent?.replace(/\s+/g, '')).toBe('—→N');
    expect(modified.getAttribute('aria-label')).toContain('Modified on 2026-03-02: D to A');

    const text = element.textContent as string;
    expect(text).toContain('Total changes');
    expect(text).toContain('3');
  });

  it('renders summary counts per employee and per shift type', () => {
    const { fixture, component } = createCompare();

    expect(component.employeeSummaries()).toEqual([
      { employeeId: 'emp-1', employeeName: 'Anna', added: 0, removed: 0, modified: 1, total: 1 },
      { employeeId: 'emp-2', employeeName: 'Bence', added: 1, removed: 1, modified: 0, total: 2 }
    ]);
    expect(component.shiftTypeSummaries()).toEqual([
      { code: 'A', before: 0, after: 1, total: 1 },
      { code: 'D', before: 2, after: 0, total: 2 },
      { code: 'N', before: 0, after: 1, total: 1 }
    ]);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Changes per employee');
    expect(text).toContain('Changes per shift type');
    expect(text).toContain('Anna');
    expect(text).toContain('Bence');
    const sections = fixture.nativeElement.querySelectorAll(
      '.summary-table-section'
    ) as NodeListOf<HTMLElement>;
    expect(sections.length).toBe(2);
    const shiftRows = Array.from(
      sections[1].querySelectorAll('tbody tr') as NodeListOf<HTMLTableRowElement>
    ).map(row => row.textContent?.replace(/\s+/g, ' ').trim());
    expect(shiftRows).toContain('D202');
    expect(shiftRows).toContain('A011');
    expect(shiftRows).toContain('N011');
  });

  it('reloads the diff when versions are swapped or changed', () => {
    const { component } = createCompare();
    component.swapVersions();

    expect(component.selectedA()).toBe('v2');
    expect(component.selectedB()).toBe('v1');
    expect(compareVersions).toHaveBeenLastCalledWith('v2', 'v1');
  });
});
