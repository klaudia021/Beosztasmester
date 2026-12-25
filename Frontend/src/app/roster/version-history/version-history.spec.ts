import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';
import type { RuleViolation, ValidationResult } from '../roster-edit.service';
import { RosterService } from '../roster.service';
import { RosterVersionService } from '../roster-version.service';
import type { RosterDiff } from '../roster-version.service';
import type { RosterVersion, RosterVersionSummary } from '../solver-run.service';
import { VersionHistory } from './version-history';

function version(overrides: Partial<RosterVersionSummary>): RosterVersionSummary {
  return {
    id: 'v1',
    horizonId: 'h1',
    versionNumber: 1,
    status: 'DRAFT',
    createdAt: '2026-03-01T10:00:00Z',
    createdBy: 'Planner',
    objectiveValue: 12.5,
    source: 'solver',
    allowedTransitions: ['PENDING_APPROVAL'],
    ...overrides
  };
}

function validation(hardViolations: RuleViolation[] = []): ValidationResult {
  return {
    isValid: hardViolations.length === 0,
    violations: hardViolations,
    hardViolations,
    softViolations: [],
    totalSoftPenalty: 0,
    penaltyDelta: 0,
    softPenaltyBreakdown: [],
    coverageGaps: [],
    coverage: [],
    newViolations: [],
    resolvedViolations: []
  };
}

const hardViolation: RuleViolation = {
  ruleCode: 'H5',
  ruleTypeCode: 'H5',
  ruleKey: 'RESPECT_UNAVAILABILITY',
  severity: 'HARD',
  message: 'Anna is unavailable on 2026-03-02',
  employeeId: 'emp-1',
  date: '2026-03-02',
  shift: 'D',
  penalty: 0
};

const diff: RosterDiff = {
  versionAId: 'v1',
  versionBId: 'v2',
  summary: {
    added: 1,
    removed: 0,
    modified: 1,
    unchanged: 4,
    totalChanges: 2,
    totalCells: 6,
    versionACells: 5,
    versionBCells: 6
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
      date: '2026-03-03T00:00:00',
      before: null,
      after: 'N',
      changeType: 'Added'
    }
  ]
};

const publishedVersion = (id: string, number: number): RosterVersion => ({
  id,
  horizonId: 'h1',
  versionNumber: number,
  status: 'PUBLISHED',
  createdAt: '2026-03-02T10:00:00Z',
  createdBy: 'Planner',
  objectiveValue: 10,
  source: 'solver',
  allowedTransitions: ['ARCHIVED'],
  solutionMetadataJson: null,
  assignments: []
});

describe('VersionHistory', () => {
  let validateVersion: ReturnType<typeof vi.fn>;
  let compareVersions: ReturnType<typeof vi.fn>;
  let getVersion: ReturnType<typeof vi.fn>;
  let publishVersion: ReturnType<typeof vi.fn>;
  let createNewVersion: ReturnType<typeof vi.fn>;
  let submitForApproval: ReturnType<typeof vi.fn>;
  let archiveVersion: ReturnType<typeof vi.fn>;
  let returnToDraft: ReturnType<typeof vi.fn>;
  let deleteVersion: ReturnType<typeof vi.fn>;
  let openRosterVersion: ReturnType<typeof vi.fn>;

  beforeEach(async () => {
    validateVersion = vi.fn(() => of(validation()));
    compareVersions = vi.fn(() => of(diff));
    getVersion = vi.fn(() => of({ ...publishedVersion('v2', 2), assignments: [] }));
    publishVersion = vi.fn(() => of(publishedVersion('v2', 2)));
    createNewVersion = vi.fn(() => of(publishedVersion('v-new', 3)));
    submitForApproval = vi.fn(() => of(version({ id: 'v2', status: 'PENDING_APPROVAL' })));
    archiveVersion = vi.fn(() => of(publishedVersion('v1', 1)));
    returnToDraft = vi.fn(() => of(version({ id: 'v2', status: 'DRAFT' })));
    deleteVersion = vi.fn(() => of(undefined));
    openRosterVersion = vi.fn();

    await TestBed.configureTestingModule({
      imports: [VersionHistory],
      providers: [
        provideRouter([]),
        { provide: RosterService, useValue: { openRosterVersion } },
        {
          provide: RosterVersionService,
          useValue: {
            validateVersion,
            compareVersions,
            getVersion,
            publishVersion,
            createNewVersion,
            submitForApproval,
            archiveVersion,
            returnToDraft,
            deleteVersion
          }
        }
      ]
    }).compileComponents();
  });

  function createHistory(versions: RosterVersionSummary[]) {
    const fixture = TestBed.createComponent(VersionHistory);
    fixture.componentRef.setInput('horizonId', 'h1');
    fixture.componentRef.setInput('versions', versions);
    fixture.detectChanges();
    return { fixture, component: fixture.componentInstance };
  }

  it('renders status chips, metadata, and lifecycle actions per status', () => {
    const versions = [
      version({
        id: 'v3',
        versionNumber: 3,
        status: 'DRAFT',
        createdBy: 'Anna Planner',
        objectiveValue: 42,
        allowedTransitions: ['PENDING_APPROVAL']
      }),
      version({
        id: 'v2',
        versionNumber: 2,
        status: 'PENDING_APPROVAL',
        createdBy: 'Bence Reviewer',
        objectiveValue: 30,
        allowedTransitions: ['PUBLISHED', 'DRAFT']
      }),
      version({
        id: 'v1',
        versionNumber: 1,
        status: 'PUBLISHED',
        createdBy: 'Solver',
        objectiveValue: 25,
        allowedTransitions: ['ARCHIVED']
      })
    ];
    const { fixture } = createHistory(versions);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Draft');
    expect(text).toContain('Pending approval');
    expect(text).toContain('Published');
    expect(text).toContain('Anna Planner');
    expect(text).toContain('Bence Reviewer');
    expect(text).toContain('42');

    const buttons = Array.from(
      fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>
    ).map(button => button.textContent?.trim());
    expect(buttons).toContain('Submit for approval');
    expect(buttons).toContain('Publish');
    expect(buttons).toContain('Archive');
    expect(buttons).toContain('New draft');
    expect(buttons).toContain('Open');
    expect(buttons).toContain('Compare');
  });

  it('lists hard violations in the publish confirmation and requires force plus a reason', () => {
    const versions = [
      version({
        id: 'v2',
        versionNumber: 2,
        status: 'PENDING_APPROVAL',
        allowedTransitions: ['PUBLISHED', 'DRAFT']
      }),
      version({
        id: 'v1',
        versionNumber: 1,
        status: 'PUBLISHED',
        allowedTransitions: ['ARCHIVED']
      })
    ];
    validateVersion.mockReturnValue(of(validation([hardViolation])));
    const { fixture, component } = createHistory(versions);
    let changedCount = 0;
    component.changed.subscribe(() => changedCount++);

    component.openPublishDialog(versions[0]);
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('1 hard rule violation(s)');
    expect(text).toContain('H5');
    expect(text).toContain('Anna is unavailable on 2026-03-02');

    expect(component.hasHardViolations()).toBe(true);
    expect(component.publishDisabled()).toBe(true);
    expect(component.publishBlockedMessage()).toContain('force publish');

    component.setPublishForce(true);
    component.setPublishReason('   ');
    expect(component.publishDisabled()).toBe(true);
    expect(component.publishBlockedMessage()).toContain('reason is required');

    component.setPublishReason('Emergency coverage approved by manager');
    expect(component.publishDisabled()).toBe(false);
    fixture.detectChanges();

    component.confirmPublish();
    expect(publishVersion).toHaveBeenCalledWith('v2', {
      force: true,
      reason: 'Emergency coverage approved by manager'
    });
    expect(changedCount).toBe(1);
  });

  it('shows employees affected by changes against the previous published version', () => {
    const versions = [
      version({
        id: 'v2',
        versionNumber: 2,
        status: 'PENDING_APPROVAL',
        allowedTransitions: ['PUBLISHED', 'DRAFT']
      }),
      version({
        id: 'v1',
        versionNumber: 1,
        status: 'PUBLISHED',
        allowedTransitions: ['ARCHIVED']
      })
    ];
    validateVersion.mockReturnValue(of(validation()));
    compareVersions.mockReturnValue(of(diff));
    const { fixture, component } = createHistory(versions);

    component.openPublishDialog(versions[0]);
    fixture.detectChanges();

    expect(compareVersions).toHaveBeenCalledWith('v1', 'v2');
    expect(component.previousPublished()?.id).toBe('v1');
    expect(component.notifiedBasis()).toBe('changes');
    expect(component.notifiedEmployees()?.map(employee => employee.employeeName))
      .toEqual(['Anna', 'Bence']);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('previously published version');
    expect(text).toContain('2 employee(s) will be notified');
    expect(text).toContain('Anna');
    expect(text).toContain('Bence');
    expect(text).toContain('No hard rule violations.');
    expect(component.publishDisabled()).toBe(false);
  });

  it('falls back to all assigned employees when no previous published version exists', () => {
    const versions = [
      version({
        id: 'v1',
        versionNumber: 1,
        status: 'PENDING_APPROVAL',
        allowedTransitions: ['PUBLISHED', 'DRAFT']
      })
    ];
    validateVersion.mockReturnValue(of(validation()));
    getVersion.mockReturnValue(of({
      ...publishedVersion('v1', 1),
      status: 'PENDING_APPROVAL',
      assignments: [
        {
          id: 'a1', rosterVersionId: 'v1', employeeId: 'emp-1', employeeName: 'Anna',
          date: '2026-03-01T00:00:00', shiftTypeId: 's1', shiftTypeCode: 'D',
          isLocked: false, source: 'solver'
        },
        {
          id: 'a2', rosterVersionId: 'v1', employeeId: 'emp-2', employeeName: 'Bence',
          date: '2026-03-01T00:00:00', shiftTypeId: 's1', shiftTypeCode: 'D',
          isLocked: false, source: 'solver'
        }
      ]
    }));
    const { fixture, component } = createHistory(versions);

    component.openPublishDialog(versions[0]);
    fixture.detectChanges();

    expect(compareVersions).not.toHaveBeenCalled();
    expect(getVersion).toHaveBeenCalledWith('v1');
    expect(component.notifiedBasis()).toBe('all');
    expect(component.notifiedEmployees()?.map(employee => employee.employeeName))
      .toEqual(['Anna', 'Bence']);
    expect(fixture.nativeElement.textContent).toContain('No previous published version exists');
  });

  it('shows CP-SAT or Greedy engine identity in Creator and Source', () => {
    const versions = [
      version({
        id: 'v2',
        versionNumber: 2,
        status: 'DRAFT',
        createdBy: 'solver',
        source: 'solver',
        solverId: 'cpsat'
      }),
      version({
        id: 'v1',
        versionNumber: 1,
        status: 'PUBLISHED',
        createdBy: 'solver',
        source: 'solver',
        solverId: 'greedy',
        allowedTransitions: ['ARCHIVED']
      })
    ];
    const { fixture, component } = createHistory(versions);

    expect(component.creatorLabel(versions[0])).toBe('CP-SAT');
    expect(component.sourceLabel(versions[0])).toBe('CP-SAT');
    expect(component.creatorLabel(versions[1])).toBe('Greedy');
    expect(component.sourceLabel(versions[1])).toBe('Greedy');

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('CP-SAT');
    expect(text).toContain('Greedy');
  });

  it('soft-deletes a version after confirmation and emits changed', () => {
    const versions = [
      version({ id: 'v1', versionNumber: 1, status: 'DRAFT' })
    ];
    const { fixture, component } = createHistory(versions);
    let changedCount = 0;
    component.changed.subscribe(() => changedCount++);

    component.openDeleteDialog(versions[0]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Delete version 1?');
    expect(fixture.nativeElement.textContent).toContain('soft-deleted');

    component.confirmDelete();

    expect(deleteVersion).toHaveBeenCalledWith('v1');
    expect(changedCount).toBe(1);
    expect(component.actionMessage()).toContain('Version 1 deleted');
  });

  it('publishes without force when there are no hard violations', () => {
    const versions = [
      version({
        id: 'v2',
        versionNumber: 2,
        status: 'PENDING_APPROVAL',
        allowedTransitions: ['PUBLISHED', 'DRAFT']
      })
    ];
    validateVersion.mockReturnValue(of(validation()));
    getVersion.mockReturnValue(of({
      ...publishedVersion('v2', 2),
      status: 'PENDING_APPROVAL',
      assignments: []
    }));
    publishVersion.mockReturnValue(of(publishedVersion('v2', 2)));
    const { fixture, component } = createHistory(versions);

    component.openPublishDialog(versions[0]);
    fixture.detectChanges();
    component.confirmPublish();

    expect(publishVersion).toHaveBeenCalledWith('v2', { force: false, reason: undefined });
    expect(fixture.componentInstance.actionMessage()).toContain('Version 2 published');
  });
});
