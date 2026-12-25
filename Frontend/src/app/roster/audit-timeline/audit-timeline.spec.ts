import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { RosterVersionService } from '../roster-version.service';
import type { AuditEntry } from '../roster-version.service';
import type { RosterVersionSummary } from '../solver-run.service';
import { VersionAuditTimeline } from './audit-timeline';

const versions: RosterVersionSummary[] = [
  {
    id: 'v2',
    horizonId: 'h1',
    versionNumber: 2,
    status: 'PUBLISHED',
    createdAt: '2026-03-02T10:00:00Z',
    createdBy: 'Planner',
    objectiveValue: 10,
    source: 'manual',
    allowedTransitions: ['ARCHIVED']
  },
  {
    id: 'v1',
    horizonId: 'h1',
    versionNumber: 1,
    status: 'ARCHIVED',
    createdAt: '2026-03-01T10:00:00Z',
    createdBy: 'Solver',
    objectiveValue: 20,
    source: 'solver',
    allowedTransitions: []
  }
];

const entries: AuditEntry[] = [
  {
    id: 'a1',
    entity: 'RosterVersion',
    entityId: 'v2',
    action: 'EDIT_ASSIGNMENT',
    userId: 'user-1',
    timestamp: '2026-03-02T11:00:00Z',
    changeJson: JSON.stringify({
      employeeId: 'emp-1',
      date: '2026-03-02',
      before: { shiftCode: 'D' },
      after: { shiftCode: 'A' }
    }),
    comment: 'coverage fix'
  },
  {
    id: 'a2',
    entity: 'RosterVersion',
    entityId: 'v2',
    action: 'PUBLISH',
    userId: '00000000-0000-0000-0000-000000000000',
    timestamp: '2026-03-02T12:00:00Z',
    changeJson: JSON.stringify({
      fromStatus: 'PENDING_APPROVAL',
      toStatus: 'PUBLISHED',
      reason: 'ready'
    }),
    comment: 'ready'
  }
];

describe('VersionAuditTimeline', () => {
  let listAudit: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    listAudit = vi.fn((_entity: string, entityId: string) =>
      of(entries.filter(entry => entry.entityId === entityId)));
    await TestBed.configureTestingModule({
      imports: [VersionAuditTimeline],
      providers: [
        { provide: RosterVersionService, useValue: { listAudit } }
      ]
    }).compileComponents();
  });

  it('renders who, when, what, and comment and filters by action type', () => {
    const fixture = TestBed.createComponent(VersionAuditTimeline);
    fixture.componentRef.setInput('versions', versions);
    fixture.detectChanges();

    expect(listAudit).toHaveBeenCalledWith('RosterVersion', 'v2');
    expect(listAudit).toHaveBeenCalledWith('RosterVersion', 'v1');
    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Assignment edited');
    expect(text).toContain('Published');
    expect(text).toContain('user-1');
    expect(text).toContain('System');
    expect(text).toContain('D → A on 2026-03-02');
    expect(text).toContain('PENDING_APPROVAL → PUBLISHED');
    expect(text).toContain('coverage fix');
    expect(text).toContain('Version 2');

    fixture.componentInstance.selectActionFilter({
      currentTarget: { value: 'PUBLISH' }
    } as unknown as Event);
    fixture.detectChanges();

    expect(fixture.componentInstance.visibleEntries()).toHaveLength(1);
    expect(fixture.componentInstance.visibleEntries()[0].action).toBe('PUBLISH');
    expect(fixture.nativeElement.textContent).not.toContain('coverage fix');
  });
});
