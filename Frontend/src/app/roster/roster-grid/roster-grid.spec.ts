import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Subject, of } from 'rxjs';
import { vi } from 'vitest';
import { RosterEditService } from '../roster-edit.service';
import type { CoverageStatus, RuleViolation, ValidationResult } from '../roster-edit.service';
import type { RosterShiftType, RosterVersion } from '../solver-run.service';
import { RosterGrid } from './roster-grid';

const shifts: RosterShiftType[] = [
  { id: 'shift-d', code: 'D', start: '06:00:00', durationMinutes: 480, isNight: false },
  { id: 'shift-a', code: 'A', start: '14:00:00', durationMinutes: 480, isNight: false },
  { id: 'shift-n', code: 'N', start: '22:00:00', durationMinutes: 480, isNight: true }
];

function makeVersion(status = 'DRAFT'): RosterVersion {
  return {
    id: 'version-1',
    horizonId: 'horizon-1',
    versionNumber: 1,
    status,
    createdAt: '2026-03-01T00:00:00Z',
    createdBy: 'solver',
    objectiveValue: 10,
    source: 'solver',
    solutionMetadataJson: null,
    shiftTypes: shifts,
    assignments: [
      {
        id: 'a1', rosterVersionId: 'version-1', employeeId: 'emp-1', employeeName: 'Anna',
        date: '2026-03-01T00:00:00', shiftTypeId: 'shift-d', shiftTypeCode: 'D',
        isLocked: false, comment: null, source: 'solver'
      },
      {
        id: 'a2', rosterVersionId: 'version-1', employeeId: 'emp-1', employeeName: 'Anna',
        date: '2026-03-02T00:00:00', shiftTypeId: 'shift-d', shiftTypeCode: 'D',
        isLocked: false, comment: null, source: 'solver'
      },
      {
        id: 'a3', rosterVersionId: 'version-1', employeeId: 'emp-2', employeeName: 'Bence',
        date: '2026-03-01T00:00:00', shiftTypeId: 'shift-a', shiftTypeCode: 'A',
        isLocked: true, comment: 'pinned', source: 'manual'
      },
      {
        id: 'a4', rosterVersionId: 'version-1', employeeId: 'emp-2', employeeName: 'Bence',
        date: '2026-03-02T00:00:00', shiftTypeId: 'shift-n', shiftTypeCode: 'N',
        isLocked: false, comment: null, source: 'solver'
      }
    ]
  };
}

function coverage(
  date: string,
  shiftType: string,
  assigned: number,
  required: number,
  maximum: number | null = required + 1
): CoverageStatus {
  return { date, shiftType, skill: null, assigned, required, maximum };
}

function emptyValidation(overrides: Partial<ValidationResult> = {}): ValidationResult {
  return {
    isValid: true,
    violations: [],
    hardViolations: [],
    softViolations: [],
    totalSoftPenalty: 0,
    penaltyDelta: 0,
    softPenaltyBreakdown: [],
    coverageGaps: [],
    coverage: [],
    newViolations: [],
    resolvedViolations: [],
    ...overrides
  };
}

const hardViolation: RuleViolation = {
  ruleCode: 'H3',
  ruleTypeCode: 'H3',
  ruleKey: 'MIN_REST_HOURS',
  severity: 'HARD',
  message: 'Not enough rest between shifts',
  employeeId: 'emp-1',
  date: '2026-03-02',
  shift: 'D',
  penalty: 0
};

const softViolation: RuleViolation = {
  ruleCode: 'S1',
  ruleTypeCode: 'S1',
  ruleKey: 'EMPLOYEE_REQUESTS',
  severity: 'SOFT',
  message: 'Employee request was not met',
  employeeId: 'emp-2',
  date: '2026-03-01',
  shift: 'A',
  penalty: 5
};

function validationAfterEdit(): ValidationResult {
  const statuses = [
    coverage('2026-03-01', 'D', 1, 2, 3),
    coverage('2026-03-01', 'A', 1, 1, 2),
    coverage('2026-03-01', 'N', 1, 1, 2)
  ];
  return emptyValidation({
    isValid: false,
    violations: [hardViolation, softViolation],
    hardViolations: [hardViolation],
    softViolations: [softViolation],
    totalSoftPenalty: 5,
    coverage: statuses,
    coverageGaps: [{
      date: '2026-03-01',
      shiftType: 'D',
      skill: null,
      required: 2,
      assigned: 1
    }]
  });
}

describe('RosterGrid edit flow', () => {
  let validateVersion: ReturnType<typeof vi.fn>;
  let patchAssignments: ReturnType<typeof vi.fn>;

  beforeAll(() => {
    if (!('ResizeObserver' in globalThis)) {
      (globalThis as unknown as { ResizeObserver: unknown }).ResizeObserver = class {
        observe(): void {}
        unobserve(): void {}
        disconnect(): void {}
      };
    }
    if (!Element.prototype.scrollIntoView) {
      Element.prototype.scrollIntoView = () => undefined;
    }
  });

  beforeEach(() => {
    validateVersion = vi.fn(() => of(emptyValidation()));
    patchAssignments = vi.fn(() => of(emptyValidation()));
    TestBed.configureTestingModule({
      imports: [RosterGrid],
      providers: [
        {
          provide: RosterEditService,
          useValue: { validateVersion, patchAssignments }
        }
      ]
    });
  });

  function createGrid(version: RosterVersion | null = makeVersion()) {
    const fixture = TestBed.createComponent(RosterGrid);
    fixture.componentRef.setInput('version', version);
    fixture.detectChanges();
    return { fixture, component: fixture.componentInstance };
  }

  it('optimistically updates a DRAFT cell, calls PATCH, and renders violations', () => {
    const { fixture, component } = createGrid();
    const patchSubject = new Subject<ValidationResult>();
    patchAssignments.mockReturnValue(patchSubject);

    expect(component.editable()).toBe(true);
    expect(component.displayedEmployees().map(employee => employee.id)).toEqual(['emp-1', 'emp-2']);

    component.openPicker('emp-1', '2026-03-01', 100, 100);
    fixture.detectChanges();
    const picker = fixture.nativeElement.querySelector('.cell-picker') as HTMLElement;
    expect(picker).toBeTruthy();

    const shiftButton = Array.from(picker.querySelectorAll('button'))
      .find(button => button.textContent?.trim() === 'N') as HTMLButtonElement;
    expect(shiftButton).toBeTruthy();
    shiftButton.click();
    fixture.detectChanges();

    expect(patchAssignments).toHaveBeenCalledTimes(1);
    expect(patchAssignments).toHaveBeenCalledWith('version-1', [{
      employeeId: 'emp-1',
      date: '2026-03-01',
      shiftTypeId: 'shift-n',
      isLocked: false,
      comment: ''
    }]);
    // Optimistic update is visible before the server responds.
    expect(component.cells().get('emp-1|2026-03-01')?.shiftTypeCode).toBe('N');
    expect(component.picker()).toBeNull();

    const full = validationAfterEdit();
    patchSubject.next({
      ...full,
      newViolations: [hardViolation],
      resolvedViolations: [],
      penaltyDelta: 5,
      fullValidation: full
    });
    fixture.detectChanges();

    expect(component.hardViolationCount()).toBe(1);
    expect(component.totalSoftPenalty()).toBe(5);
    expect(component.coverageGapCount()).toBe(1);
    expect(component.lastDelta()?.penaltyDelta).toBe(5);

    const dateColumn = component.columnDefs().find(column => column.colId === '2026-03-02');
    const rules = dateColumn?.cellClassRules as Record<string, (params: unknown) => boolean>;
    expect(rules['cell-hard-violation']({
      data: { employeeId: 'emp-1', employeeName: 'Anna' }, value: 'D'
    })).toBe(true);

    const softColumn = component.columnDefs().find(column => column.colId === '2026-03-01');
    const softRules = softColumn?.cellClassRules as Record<string, (params: unknown) => boolean>;
    expect(softRules['cell-soft-violation']({
      data: { employeeId: 'emp-2', employeeName: 'Bence' }, value: 'A'
    })).toBe(true);

    // Under-coverage is hatched on the coverage footer row for D on 2026-03-01.
    expect(softRules['coverage-under']({
      data: { employeeId: '__coverage_D', isCoverageRow: true, shiftCode: 'D', coverageKey: 'D|' },
      value: '1/2'
    })).toBe(true);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Hard violations: 1');
    expect(text).toContain('Not enough rest between shifts');
    expect(text).toContain('H3 · Min Rest Hours');
    expect(text).toContain('+5');

    const footer = component.pinnedBottomRowData();
    expect(footer.find(row => row.shiftCode === 'D')?.['2026-03-01']).toBe('1/2');
  });

  it('rolls back the optimistic update on a server error', () => {
    const { fixture, component } = createGrid();
    const patchSubject = new Subject<ValidationResult>();
    patchAssignments.mockReturnValue(patchSubject);

    component.openPicker('emp-1', '2026-03-01', 100, 100);
    component.chooseShift(shifts[2]);
    fixture.detectChanges();
    expect(component.cells().get('emp-1|2026-03-01')?.shiftTypeCode).toBe('N');
    expect(component.busy()).toBe(true);

    patchSubject.error(new HttpErrorResponse({
      status: 500,
      error: { error: 'Backend exploded' }
    }));
    fixture.detectChanges();

    expect(component.cells().get('emp-1|2026-03-01')?.shiftTypeCode).toBe('D');
    expect(component.busy()).toBe(false);
    expect(component.editError()).toContain('Backend exploded');
    expect(component.undoStack()).toHaveLength(0);
    expect(fixture.nativeElement.textContent).toContain('Backend exploded');
  });

  it('renders a published version as read-only with a lock icon and no picker', () => {
    const { fixture, component } = createGrid(makeVersion('Published'));
    expect(component.editable()).toBe(false);

    component.openPicker('emp-1', '2026-03-01', 100, 100);
    fixture.detectChanges();
    expect(component.picker()).toBeNull();
    expect(fixture.nativeElement.querySelector('.cell-picker')).toBeNull();

    const badge = fixture.nativeElement.querySelector('.read-only-badge') as HTMLElement;
    expect(badge).toBeTruthy();
    expect(badge.textContent).toContain('Read-only');
    expect(badge.textContent).toContain('🔒');
    expect(fixture.nativeElement.querySelector('.read-only-note')).toBeTruthy();
  });

  it('supports undo and redo through PATCH with the previous and new state', () => {
    const { fixture, component } = createGrid();
    const responses: Subject<ValidationResult>[] = [];
    patchAssignments.mockImplementation(() => {
      const subject = new Subject<ValidationResult>();
      responses.push(subject);
      return subject;
    });

    component.openPicker('emp-1', '2026-03-01', 100, 100);
    component.chooseShift(shifts[2]);
    fixture.detectChanges();
    responses[0].next(emptyValidation({ fullValidation: emptyValidation() }));
    fixture.detectChanges();
    expect(component.undoStack()).toHaveLength(1);
    expect(component.cells().get('emp-1|2026-03-01')?.shiftTypeCode).toBe('N');

    component.undo();
    fixture.detectChanges();
    expect(patchAssignments).toHaveBeenLastCalledWith('version-1', [{
      employeeId: 'emp-1',
      date: '2026-03-01',
      shiftTypeId: 'shift-d',
      isLocked: false,
      comment: ''
    }]);
    responses[1].next(emptyValidation({ fullValidation: emptyValidation() }));
    fixture.detectChanges();
    expect(component.cells().get('emp-1|2026-03-01')?.shiftTypeCode).toBe('D');
    expect(component.redoStack()).toHaveLength(1);

    component.redo();
    fixture.detectChanges();
    expect(patchAssignments).toHaveBeenLastCalledWith('version-1', [{
      employeeId: 'emp-1',
      date: '2026-03-01',
      shiftTypeId: 'shift-n',
      isLocked: false,
      comment: ''
    }]);
    responses[2].next(emptyValidation({ fullValidation: emptyValidation() }));
    fixture.detectChanges();
    expect(component.cells().get('emp-1|2026-03-01')?.shiftTypeCode).toBe('N');
  });

  it('bulk-locks selected cells in one PATCH', () => {
    const { component } = createGrid();
    const patchSubject = new Subject<ValidationResult>();
    patchAssignments.mockReturnValue(patchSubject);

    component.toggleSelectionMode();
    component.toggleSelectedCell('emp-1', '2026-03-01');
    component.toggleSelectedCell('emp-2', '2026-03-02');
    expect(component.selectedCells().size).toBe(2);

    component.bulkSetLock(true);
    expect(patchAssignments).toHaveBeenCalledWith('version-1', [
      {
        employeeId: 'emp-1',
        date: '2026-03-01',
        shiftTypeId: 'shift-d',
        isLocked: true,
        comment: ''
      },
      {
        employeeId: 'emp-2',
        date: '2026-03-02',
        shiftTypeId: 'shift-n',
        isLocked: true,
        comment: ''
      }
    ]);
    expect(component.cells().get('emp-1|2026-03-01')?.isLocked).toBe(true);
    expect(component.cells().get('emp-2|2026-03-02')?.isLocked).toBe(true);
    patchSubject.next(emptyValidation({ fullValidation: emptyValidation() }));
  });

  it('measures initial data preparation for an M roster (40 employees x 28 days)', () => {
    const start = new Date('2026-03-01T00:00:00Z');
    const assignments = [];
    let assignmentId = 0;
    for (let employeeIndex = 0; employeeIndex < 40; employeeIndex++) {
      for (let day = 0; day < 28; day++) {
        const date = new Date(start.getTime() + day * 86_400_000).toISOString().slice(0, 10);
        const shift = shifts[(employeeIndex + day) % shifts.length];
        assignments.push({
          id: `m-${assignmentId++}`,
          rosterVersionId: 'version-m',
          employeeId: `emp-${employeeIndex}`,
          employeeName: `Employee ${employeeIndex}`,
          date: `${date}T00:00:00`,
          shiftTypeId: shift.id,
          shiftTypeCode: shift.code,
          isLocked: false,
          comment: null,
          source: 'solver'
        });
      }
    }
    const version: RosterVersion = {
      ...makeVersion(),
      id: 'version-m',
      assignments
    };

    const begin = performance.now();
    const fixture = TestBed.createComponent(RosterGrid);
    fixture.componentRef.setInput('version', version);
    fixture.detectChanges();
    const rows = fixture.componentInstance.rowData();
    const columns = fixture.componentInstance.columnDefs();
    const elapsed = performance.now() - begin;

    expect(rows).toHaveLength(40);
    expect(columns).toHaveLength(29);
    console.info(`[perf] M roster grid initial prepare+render: ${elapsed.toFixed(1)} ms`);
    expect(elapsed).toBeLessThan(5000);
  });
});
