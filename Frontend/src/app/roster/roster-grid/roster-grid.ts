import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  Input,
  OnChanges,
  OnDestroy,
  SimpleChanges,
  signal,
  ViewChild
} from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { AgGridAngular } from 'ag-grid-angular';
import { AllCommunityModule, ModuleRegistry, themeQuartz } from 'ag-grid-community';
import type {
  CellClickedEvent,
  CellFocusedEvent,
  CellMouseOverEvent,
  ColDef,
  GetRowIdParams,
  GridApi,
  GridReadyEvent
} from 'ag-grid-community';
import { Subscription } from 'rxjs';
import { RosterEditService } from '../roster-edit.service';
import type {
  CoverageStatus,
  PatchAssignmentRequest,
  RuleViolation,
  ValidationResult
} from '../roster-edit.service';
import type { RosterShiftType, RosterVersion } from '../solver-run.service';

ModuleRegistry.registerModules([AllCommunityModule]);

interface CellState {
  employeeId: string;
  employeeName: string;
  date: string;
  shiftTypeId: string | null;
  shiftTypeCode: string | null;
  isLocked: boolean;
  comment: string | null;
}

interface CellSnapshot {
  shiftTypeId: string | null;
  shiftTypeCode: string | null;
  isLocked: boolean;
  comment: string | null;
}

interface CellUpdate {
  employeeId: string;
  date: string;
  after: CellSnapshot;
}

interface EditChange {
  employeeId: string;
  date: string;
  before: CellSnapshot;
  after: CellSnapshot;
}

interface EditAction {
  changes: EditChange[];
}

interface PickerState {
  employeeId: string;
  employeeName: string;
  date: string;
  x: number;
  y: number;
}

interface RosterRow {
  employeeId: string;
  employeeName: string;
  isCoverageRow?: boolean;
  shiftCode?: string;
  coverageKey?: string;
  [date: string]: unknown;
}

interface CoverageRowDef {
  key: string;
  shiftCode: string;
  skill: string | null;
  label: string;
}

interface ViolationGroup {
  id: string;
  code: string;
  key: string;
  severity: string;
  items: RuleViolation[];
}

interface EmployeeOption {
  id: string;
  name: string;
}

type HistoryMode = 'push' | 'undo' | 'redo' | 'none';

@Component({
  selector: 'app-roster-grid',
  standalone: true,
  imports: [AgGridAngular],
  templateUrl: './roster-grid.html',
  styleUrl: './roster-grid.css'
})
export class RosterGrid implements OnChanges, OnDestroy {
  readonly theme = themeQuartz;
  private readonly editService = inject(RosterEditService);
  private readonly injector = inject(Injector);

  @ViewChild('gridWrapper') private gridWrapper?: ElementRef<HTMLElement>;
  @Input() version: RosterVersion | null = null;

  private gridApi: GridApi<RosterRow> | null = null;
  private validationSub?: Subscription;
  private patchSub?: Subscription;
  private currentVersionId: string | null = null;

  readonly currentVersion = signal<RosterVersion | null>(null);
  readonly cells = signal<Map<string, CellState>>(new Map());
  readonly baseEmployees = signal<EmployeeOption[]>([]);
  readonly validation = signal<ValidationResult | null>(null);
  readonly validationLoading = signal(false);
  readonly validationError = signal<string | null>(null);
  readonly lastDelta = signal<{
    newViolations: RuleViolation[];
    resolvedViolations: RuleViolation[];
    penaltyDelta: number;
  } | null>(null);
  readonly editError = signal<string | null>(null);
  readonly busy = signal(false);

  readonly picker = signal<PickerState | null>(null);
  readonly pickerComment = signal('');
  readonly pickerLocked = signal(false);

  readonly viewMode = signal<'unit' | 'employee' | 'shift'>('unit');
  readonly selectedEmployee = signal('');
  readonly selectedShift = signal('');
  readonly employeeSearch = signal('');
  readonly dateSearch = signal('');
  readonly selectionMode = signal(false);
  readonly selectedCells = signal<Set<string>>(new Set());
  readonly focusedCell = signal<{ employeeId: string; date: string } | null>(null);
  readonly undoStack = signal<EditAction[]>([]);
  readonly redoStack = signal<EditAction[]>([]);
  readonly hoverTooltip = signal<{ text: string; x: number; y: number } | null>(null);

  readonly editable = computed(() =>
    (this.currentVersion()?.status ?? '').toUpperCase() === 'DRAFT'
  );

  readonly shiftTypes = computed<RosterShiftType[]>(() => {
    const versionTypes = this.currentVersion()?.shiftTypes ?? [];
    if (versionTypes.length > 0) {
      return [...versionTypes].sort((left, right) =>
        left.start.localeCompare(right.start) || left.code.localeCompare(right.code));
    }

    const byCode = new Map<string, RosterShiftType>();
    for (const cell of this.cells().values()) {
      if (cell.shiftTypeId && cell.shiftTypeCode && !byCode.has(cell.shiftTypeCode)) {
        byCode.set(cell.shiftTypeCode, {
          id: cell.shiftTypeId,
          code: cell.shiftTypeCode,
          start: '',
          durationMinutes: 0,
          isNight: cell.shiftTypeCode === 'N'
        });
      }
    }
    const rank = (code: string) => {
      const index = ['D', 'A', 'N'].indexOf(code);
      return index < 0 ? 99 : index;
    };
    return [...byCode.values()].sort((left, right) =>
      rank(left.code) - rank(right.code) || left.code.localeCompare(right.code));
  });

  readonly allEmployees = computed<EmployeeOption[]>(() => {
    const map = new Map<string, string>();
    for (const employee of this.baseEmployees()) {
      map.set(employee.id, employee.name);
    }
    for (const cell of this.cells().values()) {
      if (!map.has(cell.employeeId)) map.set(cell.employeeId, cell.employeeName);
    }
    return [...map.entries()]
      .map(([id, name]) => ({ id, name }))
      .sort((left, right) => left.name.localeCompare(right.name));
  });

  readonly allDates = computed<string[]>(() => {
    const dates = new Set<string>();
    for (const key of this.cells().keys()) {
      dates.add(key.slice(key.indexOf('|') + 1));
    }
    for (const item of this.validation()?.coverage ?? []) {
      dates.add(this.normalizeDate(item.date) ?? '');
    }
    dates.delete('');
    return [...dates].sort();
  });

  readonly displayedDates = computed<string[]>(() => {
    const search = this.dateSearch().trim();
    return search
      ? this.allDates().filter(date => date.includes(search))
      : this.allDates();
  });

  readonly displayedEmployees = computed<EmployeeOption[]>(() => {
    const mode = this.viewMode();
    const selected = this.selectedEmployee();
    const search = this.employeeSearch().trim().toLowerCase();
    let list = this.allEmployees();
    if (mode === 'employee' && selected) {
      list = list.filter(employee => employee.id === selected);
    } else if (search) {
      list = list.filter(employee => employee.name.toLowerCase().includes(search));
    }
    return list;
  });

  readonly rowData = computed<RosterRow[]>(() => {
    const cells = this.cells();
    const dates = this.displayedDates();
    return this.displayedEmployees().map(employee => {
      const row: RosterRow = {
        employeeId: employee.id,
        employeeName: employee.name
      };
      for (const date of dates) {
        row[date] = cells.get(this.cellKey(employee.id, date))?.shiftTypeCode ?? '';
      }
      return row;
    });
  });

  readonly coverageMap = computed<Map<string, Map<string, CoverageStatus>>>(() => {
    const map = new Map<string, Map<string, CoverageStatus>>();
    const keyOf = (shiftType: string, skill: string | null) => `${shiftType}|${skill ?? ''}`;
    for (const item of this.validation()?.coverage ?? []) {
      const date = this.normalizeDate(item.date);
      if (!date) continue;
      let byKey = map.get(date);
      if (!byKey) {
        byKey = new Map();
        map.set(date, byKey);
      }
      byKey.set(keyOf(item.shiftType, item.skill), item);
    }
    if (map.size === 0) {
      for (const gap of this.validation()?.coverageGaps ?? []) {
        const date = this.normalizeDate(gap.date);
        if (!date) continue;
        let byKey = map.get(date);
        if (!byKey) {
          byKey = new Map();
          map.set(date, byKey);
        }
        byKey.set(keyOf(gap.shiftType, gap.skill), {
          date,
          shiftType: gap.shiftType,
          skill: gap.skill,
          required: gap.required,
          maximum: null,
          assigned: gap.assigned
        });
      }
    }
    return map;
  });

  readonly coverageRowDefs = computed<CoverageRowDef[]>(() => {
    const defs = new Map<string, CoverageRowDef>();
    for (const byKey of this.coverageMap().values()) {
      for (const [key, status] of byKey) {
        if (defs.has(key)) continue;
        defs.set(key, {
          key,
          shiftCode: status.shiftType,
          skill: status.skill,
          label: status.skill
            ? `Coverage ${status.shiftType} · ${status.skill}`
            : `Coverage ${status.shiftType}`
        });
      }
    }
    const preferred = ['D', 'A', 'N'];
    const rank = (code: string) => {
      const index = preferred.indexOf(code);
      return index < 0 ? 99 : index;
    };
    let list = [...defs.values()].sort((left, right) =>
      rank(left.shiftCode) - rank(right.shiftCode) ||
      left.shiftCode.localeCompare(right.shiftCode) ||
      (left.skill ?? '').localeCompare(right.skill ?? ''));
    if (this.viewMode() === 'shift' && this.selectedShift()) {
      list = list.filter(def => def.shiftCode === this.selectedShift());
    }
    return list;
  });

  readonly pinnedBottomRowData = computed<RosterRow[]>(() => {
    const dates = this.displayedDates();
    const coverage = this.coverageMap();
    return this.coverageRowDefs().map(def => {
      const row: RosterRow = {
        employeeId: `__coverage_${def.key}`,
        employeeName: def.label,
        isCoverageRow: true,
        shiftCode: def.shiftCode,
        coverageKey: def.key
      };
      for (const date of dates) {
        const status = coverage.get(date)?.get(def.key);
        row[date] = status ? `${status.assigned}/${status.required}` : '';
      }
      return row;
    });
  });

  readonly violationMap = computed(() => {
    const map = new Map<string, { hard: RuleViolation[]; soft: RuleViolation[] }>();
    for (const violation of this.validation()?.violations ?? []) {
      const employeeId = violation.employeeId ?? violation.affectedEmployeeId ?? null;
      const date = this.normalizeDate(violation.date ?? violation.affectedDate ?? null);
      if (!employeeId || !date) continue;
      const key = this.cellKey(employeeId, date);
      const entry = map.get(key) ?? { hard: [], soft: [] };
      if (violation.severity === 'HARD') entry.hard.push(violation);
      else entry.soft.push(violation);
      map.set(key, entry);
    }
    return map;
  });

  readonly violationGroups = computed<ViolationGroup[]>(() => {
    const groups = new Map<string, ViolationGroup>();
    for (const violation of this.validation()?.violations ?? []) {
      const id = `${violation.ruleCode}|${violation.ruleKey}|${violation.severity}`;
      let group = groups.get(id);
      if (!group) {
        group = {
          id,
          code: violation.ruleCode,
          key: violation.ruleKey,
          severity: violation.severity,
          items: []
        };
        groups.set(id, group);
      }
      group.items.push(violation);
    }
    return [...groups.values()].sort((left, right) => {
      if (left.severity !== right.severity) return left.severity === 'HARD' ? -1 : 1;
      return left.code.localeCompare(right.code) || left.key.localeCompare(right.key);
    });
  });

  readonly hardViolationCount = computed(() =>
    this.validation()?.hardViolations?.length ?? 0
  );
  readonly totalSoftPenalty = computed(() =>
    this.validation()?.totalSoftPenalty ?? 0
  );
  readonly coverageGapCount = computed(() =>
    this.validation()?.coverageGaps?.length ?? 0
  );
  readonly canUndo = computed(() =>
    this.editable() && !this.busy() && this.undoStack().length > 0
  );
  readonly canRedo = computed(() =>
    this.editable() && !this.busy() && this.redoStack().length > 0
  );
  readonly pickerMessages = computed<string[]>(() => {
    const picker = this.picker();
    if (!picker) return [];
    return this.cellMessages(picker.employeeId, picker.date);
  });
  readonly isEmptyRoster = computed(() =>
    this.displayedEmployees().length === 0
  );

  readonly getRowId = (params: GetRowIdParams<RosterRow>) =>
    params.data?.employeeId ?? '';

  readonly columnDefs = computed<ColDef<RosterRow>[]>(() => {
    const dates = this.displayedDates();
    const columns: ColDef<RosterRow>[] = [{
      colId: 'employeeName',
      field: 'employeeName',
      headerName: 'Employee',
      pinned: 'left',
      width: 190,
      minWidth: 140,
      cellClassRules: {
        'coverage-label': params => this.isCoverageRow(params.data),
        'employee-name-cell': params => !this.isCoverageRow(params.data)
      },
      valueFormatter: params =>
        this.isCoverageRow(params.data) ? String(params.value ?? '') : String(params.value ?? ''),
      suppressKeyboardEvent: params =>
        ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(params.event.key)
    }];

    for (const date of dates) {
      columns.push({
        colId: date,
        field: date,
        headerName: date,
        headerTooltip: date,
        width: 92,
        minWidth: 78,
        suppressKeyboardEvent: params =>
          ['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(params.event.key),
        cellClassRules: {
          'shift-day': params => !this.isCoverageRow(params.data) && params.value === 'D',
          'shift-afternoon': params => !this.isCoverageRow(params.data) && params.value === 'A',
          'shift-night': params => !this.isCoverageRow(params.data) && params.value === 'N',
          'shift-off': params => !this.isCoverageRow(params.data) && !params.value,
          'cell-hard-violation': params =>
            !this.isCoverageRow(params.data) &&
            this.cellSeverity(params.data?.employeeId, date) === 'hard',
          'cell-soft-violation': params =>
            !this.isCoverageRow(params.data) &&
            this.cellSeverity(params.data?.employeeId, date) === 'soft',
          'coverage-under': params =>
            this.isCoverageRow(params.data)
              ? this.coverageKeyState(params.data?.coverageKey, date) === 'under'
              : this.isUnderCoveredCell(params.data?.employeeId, date),
          'coverage-over': params =>
            this.isCoverageRow(params.data) &&
            this.coverageKeyState(params.data?.coverageKey, date) === 'over',
          'coverage-ok': params =>
            this.isCoverageRow(params.data) &&
            this.coverageKeyState(params.data?.coverageKey, date) === 'ok',
          'cell-locked': params =>
            !this.isCoverageRow(params.data) &&
            Boolean(this.getCell(params.data?.employeeId, date)?.isLocked),
          'cell-selected': params =>
            !this.isCoverageRow(params.data) &&
            this.selectedCells().has(this.cellKey(params.data?.employeeId, date)),
          'cell-focused': params =>
            !this.isCoverageRow(params.data) &&
            this.focusedCell()?.employeeId === params.data?.employeeId &&
            this.focusedCell()?.date === date,
          'view-dimmed': params =>
            !this.isCoverageRow(params.data) &&
            this.isDimmedByShiftView(params.data?.employeeId, date),
          'cell-read-only': params =>
            !this.isCoverageRow(params.data) && !this.editable()
        },
        valueFormatter: params =>
          this.formatCellValue(params.data, date, params.value)
      });
    }
    return columns;
  });

  constructor() {
    effect(() => {
      // Re-evaluate cell class rules whenever visual state changes.
      this.cells();
      this.validation();
      this.selectedCells();
      this.focusedCell();
      this.viewMode();
      this.selectedShift();
      this.editable();
      this.busy();
      if (this.gridApi) {
        this.gridApi.refreshCells({ force: true });
      }
    });
  }

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['version']) {
      this.loadVersion(this.version);
    }
  }

  ngOnDestroy(): void {
    this.validationSub?.unsubscribe();
    this.patchSub?.unsubscribe();
  }

  onGridReady(event: GridReadyEvent<RosterRow>): void {
    this.gridApi = event.api;
    this.gridApi.refreshCells({ force: true });
  }

  onCellClicked(event: CellClickedEvent<RosterRow>): void {
    const data = event.data;
    if (!data || this.isCoverageRow(data)) return;
    const date = event.column.getColId();
    if (!date || date === 'employeeName') return;

    this.hoverTooltip.set(null);
    this.focusedCell.set({ employeeId: data.employeeId, date });
    if (!this.editable() || this.busy()) return;

    const mouse = event.event as MouseEvent | undefined;
    if (this.selectionMode() || mouse?.shiftKey) {
      this.toggleSelectedCell(data.employeeId, date);
      return;
    }
    this.openPicker(data.employeeId, date, mouse?.clientX ?? 140, mouse?.clientY ?? 140);
  }

  onCellFocused(event: CellFocusedEvent<RosterRow>): void {
    if (event.rowPinned || event.rowIndex === null || event.rowIndex < 0) return;
    const colId = typeof event.column === 'string'
      ? event.column
      : event.column?.getColId();
    if (!colId || colId === 'employeeName') return;
    const data = this.gridApi?.getDisplayedRowAtIndex(event.rowIndex)?.data;
    if (!data || this.isCoverageRow(data)) return;
    this.focusedCell.set({ employeeId: data.employeeId, date: colId });
  }

  onCellMouseOver(event: CellMouseOverEvent<RosterRow>): void {
    if (!event.data) return;
    const date = event.column.getColId();
    if (!date || date === 'employeeName') return;
    const text = this.cellTooltip(event.data, date);
    if (!text) {
      this.hoverTooltip.set(null);
      return;
    }
    const mouse = event.event as MouseEvent | undefined;
    this.hoverTooltip.set({
      text,
      x: (mouse?.clientX ?? 0) + 12,
      y: (mouse?.clientY ?? 0) + 12
    });
  }

  onCellMouseOut(): void {
    this.hoverTooltip.set(null);
  }

  onKeydown(event: KeyboardEvent): void {
    if (this.picker()) {
      if (event.key === 'Escape') {
        event.preventDefault();
        this.closePicker();
      }
      return;
    }

    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'z') {
      event.preventDefault();
      if (event.shiftKey) this.redo();
      else this.undo();
      return;
    }
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'y') {
      event.preventDefault();
      this.redo();
      return;
    }

    const focused = this.focusedCell();
    if (event.key === 'Escape') {
      if (this.selectionMode() || this.selectedCells().size > 0) {
        this.clearSelection();
      } else {
        this.focusedCell.set(null);
      }
      return;
    }
    if (!focused) return;

    const rows = this.displayedEmployees();
    const cols = this.displayedDates();
    const rowIndex = rows.findIndex(employee => employee.id === focused.employeeId);
    const colIndex = cols.indexOf(focused.date);

    if (event.key === 'Enter') {
      if (rowIndex < 0 || colIndex < 0) return;
      if (!this.editable() || this.busy() || this.selectionMode()) return;
      event.preventDefault();
      const rect = this.cellElement(rowIndex, focused.date)?.getBoundingClientRect();
      this.openPicker(
        focused.employeeId,
        focused.date,
        rect ? rect.left + rect.width / 2 : 160,
        rect ? rect.bottom : 160
      );
      return;
    }

    if (rowIndex < 0 || colIndex < 0) return;
    let nextRow = rowIndex;
    let nextCol = colIndex;
    switch (event.key) {
      case 'ArrowLeft': nextCol = Math.max(0, colIndex - 1); break;
      case 'ArrowRight': nextCol = Math.min(cols.length - 1, colIndex + 1); break;
      case 'ArrowUp': nextRow = Math.max(0, rowIndex - 1); break;
      case 'ArrowDown': nextRow = Math.min(rows.length - 1, rowIndex + 1); break;
      default: return;
    }
    event.preventDefault();
    if (nextRow === rowIndex && nextCol === colIndex) return;
    this.focusGridCell(rows[nextRow].id, cols[nextCol]);
  }

  onViewModeChange(event: Event): void {
    const value = (event.currentTarget as HTMLSelectElement).value as 'unit' | 'employee' | 'shift';
    this.viewMode.set(value);
    if (value !== 'employee') this.selectedEmployee.set('');
    if (value !== 'shift') this.selectedShift.set('');
  }

  onEmployeeSelect(event: Event): void {
    this.selectedEmployee.set((event.currentTarget as HTMLSelectElement).value);
  }

  onShiftSelect(event: Event): void {
    this.selectedShift.set((event.currentTarget as HTMLSelectElement).value);
  }

  onEmployeeSearch(event: Event): void {
    this.employeeSearch.set((event.currentTarget as HTMLInputElement).value);
  }

  onDateSearch(event: Event): void {
    this.dateSearch.set((event.currentTarget as HTMLInputElement).value);
  }

  toggleSelectionMode(): void {
    const next = !this.selectionMode();
    this.selectionMode.set(next);
    if (!next) this.selectedCells.set(new Set());
  }

  clearSelection(): void {
    this.selectionMode.set(false);
    this.selectedCells.set(new Set());
    this.focusedCell.set(null);
  }

  toggleSelectedCell(employeeId: string, date: string): void {
    if (!this.editable() || !this.getCell(employeeId, date)) return;
    const key = this.cellKey(employeeId, date);
    const next = new Set(this.selectedCells());
    if (next.has(key)) next.delete(key);
    else next.add(key);
    this.selectedCells.set(next);
  }

  bulkSetLock(locked: boolean): void {
    if (!this.editable() || this.busy()) return;
    const updates: CellUpdate[] = [];
    for (const key of this.selectedCells()) {
      const [employeeId, date] = key.split('|');
      const cell = this.getCell(employeeId, date);
      if (!cell || cell.isLocked === locked) continue;
      updates.push({
        employeeId,
        date,
        after: {
          shiftTypeId: cell.shiftTypeId,
          shiftTypeCode: cell.shiftTypeCode,
          isLocked: locked,
          comment: cell.comment ?? ''
        }
      });
    }
    this.selectedCells.set(new Set());
    this.selectionMode.set(false);
    if (updates.length === 0) return;
    this.applyChanges(updates, 'push');
  }

  openPicker(employeeId: string, date: string, x: number, y: number): void {
    if (!this.editable()) return;
    const cell = this.getCell(employeeId, date);
    const employeeName = cell?.employeeName
      ?? this.allEmployees().find(employee => employee.id === employeeId)?.name
      ?? 'Unknown employee';
    this.pickerComment.set(cell?.comment ?? '');
    this.pickerLocked.set(cell?.isLocked ?? false);
    this.hoverTooltip.set(null);
    const maxX = typeof window === 'undefined' ? x : window.innerWidth - 340;
    const maxY = typeof window === 'undefined' ? y : window.innerHeight - 320;
    this.picker.set({
      employeeId,
      date,
      employeeName,
      x: Math.max(8, Math.min(x, Math.max(8, maxX))),
      y: Math.max(8, Math.min(y, Math.max(8, maxY)))
    });
    afterNextRender(() => {
      this.gridWrapper?.nativeElement
        .querySelector<HTMLElement>('.cell-picker .picker-shifts button')
        ?.focus();
    }, { injector: this.injector });
  }

  closePicker(): void {
    this.picker.set(null);
  }

  onPickerKeydown(event: KeyboardEvent): void {
    event.stopPropagation();
    if (event.key === 'Escape') {
      event.preventDefault();
      this.closePicker();
    }
  }

  onPickerCommentInput(event: Event): void {
    this.pickerComment.set((event.currentTarget as HTMLInputElement).value);
  }

  isPickerShift(shiftId: string): boolean {
    const picker = this.picker();
    if (!picker) return false;
    return this.getCell(picker.employeeId, picker.date)?.shiftTypeId === shiftId;
  }

  isPickerOff(): boolean {
    const picker = this.picker();
    if (!picker) return true;
    return !this.getCell(picker.employeeId, picker.date)?.shiftTypeId;
  }

  chooseShift(shift: RosterShiftType): void {
    const picker = this.picker();
    if (!picker || !this.editable() || this.busy()) return;
    const cell = this.getCell(picker.employeeId, picker.date);
    const comment = this.pickerComment().trim();
    if (
      cell &&
      cell.shiftTypeId === shift.id &&
      cell.isLocked === this.pickerLocked() &&
      (cell.comment ?? '') === comment
    ) {
      this.closePicker();
      return;
    }
    this.closePicker();
    this.applyChanges([{
      employeeId: picker.employeeId,
      date: picker.date,
      after: {
        shiftTypeId: shift.id,
        shiftTypeCode: shift.code,
        isLocked: this.pickerLocked(),
        comment
      }
    }], 'push');
  }

  chooseOff(): void {
    const picker = this.picker();
    if (!picker || !this.editable() || this.busy()) return;
    this.closePicker();
    this.applyChanges([{
      employeeId: picker.employeeId,
      date: picker.date,
      after: {
        shiftTypeId: null,
        shiftTypeCode: null,
        isLocked: false,
        comment: this.pickerComment().trim()
      }
    }], 'push');
  }

  clearCell(): void {
    const picker = this.picker();
    if (!picker || !this.editable() || this.busy()) return;
    this.closePicker();
    this.applyChanges([{
      employeeId: picker.employeeId,
      date: picker.date,
      after: {
        shiftTypeId: null,
        shiftTypeCode: null,
        isLocked: false,
        comment: ''
      }
    }], 'push');
  }

  togglePickerLock(event: Event): void {
    const locked = (event.currentTarget as HTMLInputElement).checked;
    this.pickerLocked.set(locked);
    const picker = this.picker();
    if (!picker) return;
    const cell = this.getCell(picker.employeeId, picker.date);
    if (!cell || !this.editable() || this.busy()) return;
    this.applyChanges([{
      employeeId: picker.employeeId,
      date: picker.date,
      after: {
        shiftTypeId: cell.shiftTypeId,
        shiftTypeCode: cell.shiftTypeCode,
        isLocked: locked,
        comment: this.pickerComment().trim()
      }
    }], 'push');
  }

  savePickerComment(event?: Event): void {
    event?.preventDefault();
    event?.stopPropagation();
    const picker = this.picker();
    if (!picker || !this.editable() || this.busy()) return;
    const cell = this.getCell(picker.employeeId, picker.date);
    if (!cell) {
      this.closePicker();
      return;
    }
    const comment = this.pickerComment().trim();
    const locked = this.pickerLocked();
    this.closePicker();
    if ((cell.comment ?? '') === comment && cell.isLocked === locked) return;
    this.applyChanges([{
      employeeId: picker.employeeId,
      date: picker.date,
      after: {
        shiftTypeId: cell.shiftTypeId,
        shiftTypeCode: cell.shiftTypeCode,
        isLocked: locked,
        comment
      }
    }], 'push');
  }

  undo(): void {
    if (!this.editable() || this.busy()) return;
    const stack = this.undoStack();
    const action = stack[stack.length - 1];
    if (!action) return;
    this.undoStack.set(stack.slice(0, -1));
    const updates: CellUpdate[] = action.changes.map(change => ({
      employeeId: change.employeeId,
      date: change.date,
      after: change.before
    }));
    this.applyChanges(updates, 'undo', action);
  }

  redo(): void {
    if (!this.editable() || this.busy()) return;
    const stack = this.redoStack();
    const action = stack[stack.length - 1];
    if (!action) return;
    this.redoStack.set(stack.slice(0, -1));
    const updates: CellUpdate[] = action.changes.map(change => ({
      employeeId: change.employeeId,
      date: change.date,
      after: change.after
    }));
    this.applyChanges(updates, 'redo', action);
  }

  focusViolation(violation: RuleViolation): void {
    const employeeId = violation.employeeId ?? violation.affectedEmployeeId ?? null;
    const date = this.normalizeDate(violation.date ?? violation.affectedDate ?? null);
    if (!date) return;

    const employeeVisible = employeeId
      ? this.displayedEmployees().some(employee => employee.id === employeeId)
      : false;
    const dateVisible = this.displayedDates().includes(date);
    if (!employeeVisible || !dateVisible) {
      this.viewMode.set('unit');
      this.selectedEmployee.set('');
      this.selectedShift.set('');
      this.employeeSearch.set('');
      this.dateSearch.set('');
    }

    afterNextRender(() => {
      const rows = this.displayedEmployees();
      const dateKey = this.displayedDates().includes(date) ? date : this.displayedDates()[0];
      if (!dateKey) return;
      let targetEmployee = employeeId;
      if (!targetEmployee || !rows.some(employee => employee.id === targetEmployee)) {
        const matching = violation.shift
          ? rows.find(employee =>
              this.getCell(employee.id, dateKey)?.shiftTypeCode === violation.shift)
          : undefined;
        targetEmployee = matching?.id ?? rows[0]?.id ?? null;
      }
      if (targetEmployee) {
        this.focusGridCell(targetEmployee, dateKey);
      } else {
        this.gridApi?.ensureColumnVisible(dateKey);
      }
    }, { injector: this.injector });
  }

  isViolationFocusable(violation: RuleViolation): boolean {
    return Boolean(this.normalizeDate(violation.date ?? violation.affectedDate ?? null));
  }

  violationContext(violation: RuleViolation): string | null {
    const parts: string[] = [];
    const employeeId = violation.employeeId ?? violation.affectedEmployeeId ?? null;
    if (employeeId) {
      const name = this.allEmployees().find(employee => employee.id === employeeId)?.name
        ?? this.getCell(employeeId, this.normalizeDate(violation.date ?? violation.affectedDate ?? '') ?? '')?.employeeName;
      if (name) parts.push(name);
    }
    const date = this.normalizeDate(violation.date ?? violation.affectedDate ?? null);
    if (date) parts.push(date);
    if (violation.shift) parts.push(violation.shift);
    return parts.length ? parts.join(' · ') : null;
  }

  formatRuleKey(key: string): string {
    return key
      .replace(/_/g, ' ')
      .toLowerCase()
      .replace(/\b\w/g, character => character.toUpperCase());
  }

  formatDelta(value: number): string {
    const rounded = Math.round((value ?? 0) * 100) / 100;
    return rounded > 0 ? `+${rounded}` : `${rounded}`;
  }

  private loadVersion(version: RosterVersion | null): void {
    this.validationSub?.unsubscribe();
    this.patchSub?.unsubscribe();
    this.currentVersion.set(version);
    this.currentVersionId = version?.id ?? null;
    this.validation.set(null);
    this.validationLoading.set(false);
    this.validationError.set(null);
    this.lastDelta.set(null);
    this.editError.set(null);
    this.busy.set(false);
    this.picker.set(null);
    this.selectionMode.set(false);
    this.selectedCells.set(new Set());
    this.focusedCell.set(null);
    this.undoStack.set([]);
    this.redoStack.set([]);
    this.hoverTooltip.set(null);
    this.viewMode.set('unit');
    this.selectedEmployee.set('');
    this.selectedShift.set('');
    this.employeeSearch.set('');
    this.dateSearch.set('');

    const cells = new Map<string, CellState>();
    const employees = new Map<string, string>();
    const shiftTypes = version?.shiftTypes ?? [];
    for (const assignment of version?.assignments ?? []) {
      const date = this.normalizeDate(assignment.date) ?? assignment.date.slice(0, 10);
      const key = this.cellKey(assignment.employeeId, date);
      const employeeName = assignment.employeeName?.trim() || 'Unknown employee';
      const code = assignment.shiftTypeCode
        ?? shiftTypes.find(shift => shift.id === assignment.shiftTypeId)?.code
        ?? 'UNKNOWN';
      cells.set(key, {
        employeeId: assignment.employeeId,
        employeeName,
        date,
        shiftTypeId: assignment.shiftTypeId,
        shiftTypeCode: code,
        isLocked: assignment.isLocked,
        comment: assignment.comment ?? null
      });
      employees.set(assignment.employeeId, employeeName);
    }
    this.cells.set(cells);
    this.baseEmployees.set(
      [...employees.entries()].map(([id, name]) => ({ id, name }))
    );

    if (!version) return;
    this.validationLoading.set(true);
    this.validationSub = this.editService.validateVersion(version.id).subscribe({
      next: result => {
        if (this.currentVersionId !== version.id) return;
        this.validation.set(this.normalizeValidation(result));
        this.validationLoading.set(false);
      },
      error: error => {
        if (this.currentVersionId !== version.id) return;
        this.validationLoading.set(false);
        this.validationError.set(
          this.errorMessage(error, 'Could not validate the roster.')
        );
      }
    });
  }

  private applyChanges(
    updates: CellUpdate[],
    history: HistoryMode,
    historyAction?: EditAction
  ): void {
    const version = this.currentVersion();
    if (!version || !this.editable() || this.busy() || updates.length === 0) return;

    const previousCells = this.cells();
    const optimistic = new Map(previousCells);
    const actions: EditChange[] = [];

    for (const update of updates) {
      const key = this.cellKey(update.employeeId, update.date);
      const existing = previousCells.get(key);
      const before: CellSnapshot = existing
        ? {
            shiftTypeId: existing.shiftTypeId,
            shiftTypeCode: existing.shiftTypeCode,
            isLocked: existing.isLocked,
            comment: existing.comment
          }
        : { shiftTypeId: null, shiftTypeCode: null, isLocked: false, comment: null };
      actions.push({
        employeeId: update.employeeId,
        date: update.date,
        before,
        after: update.after
      });

      if (!update.after.shiftTypeId) {
        optimistic.delete(key);
      } else {
        const employeeName = existing?.employeeName
          ?? this.allEmployees().find(employee => employee.id === update.employeeId)?.name
          ?? 'Unknown employee';
        optimistic.set(key, {
          employeeId: update.employeeId,
          employeeName,
          date: update.date,
          shiftTypeId: update.after.shiftTypeId,
          shiftTypeCode: update.after.shiftTypeCode ?? 'UNKNOWN',
          isLocked: update.after.isLocked,
          comment: update.after.comment
        });
      }
    }

    this.cells.set(optimistic);
    this.busy.set(true);
    this.editError.set(null);
    this.hoverTooltip.set(null);

    const request: PatchAssignmentRequest[] = actions.map(action => ({
      employeeId: action.employeeId,
      date: action.date,
      shiftTypeId: action.after.shiftTypeId,
      isLocked: action.after.shiftTypeId ? action.after.isLocked : false,
      comment: action.after.comment ?? ''
    }));

    this.patchSub = this.editService.patchAssignments(version.id, request).subscribe({
      next: response => {
        this.busy.set(false);
        const full = this.normalizeValidation(response.fullValidation ?? response);
        this.validation.set(full);
        this.lastDelta.set({
          newViolations: response.newViolations ?? [],
          resolvedViolations: response.resolvedViolations ?? [],
          penaltyDelta: response.penaltyDelta ?? 0
        });
        this.recordHistory(history, { changes: actions }, historyAction);
      },
      error: error => {
        this.busy.set(false);
        this.cells.set(previousCells);
        if (history === 'undo' && historyAction) {
          this.undoStack.update(stack => [...stack, historyAction]);
        } else if (history === 'redo' && historyAction) {
          this.redoStack.update(stack => [...stack, historyAction]);
        }
        this.editError.set(
          this.errorMessage(error, 'Could not save the roster change. The edit was rolled back.')
        );
        const picker = this.picker();
        if (picker) {
          const cell = previousCells.get(this.cellKey(picker.employeeId, picker.date));
          this.pickerLocked.set(cell?.isLocked ?? false);
          this.pickerComment.set(cell?.comment ?? '');
        }
      }
    });
  }

  private recordHistory(
    mode: HistoryMode,
    action: EditAction,
    original?: EditAction
  ): void {
    if (mode === 'none') return;
    if (mode === 'push') {
      this.undoStack.update(stack => [...stack.slice(-49), action]);
      this.redoStack.set([]);
    } else if (mode === 'undo' && original) {
      this.redoStack.update(stack => [...stack, original]);
    } else if (mode === 'redo' && original) {
      this.undoStack.update(stack => [...stack, original]);
    }
  }

  private normalizeValidation(value: ValidationResult): ValidationResult {
    return {
      ...value,
      isValid: value.isValid ?? true,
      violations: value.violations ?? [],
      hardViolations: value.hardViolations ?? [],
      softViolations: value.softViolations ?? [],
      totalSoftPenalty: value.totalSoftPenalty ?? 0,
      penaltyDelta: value.penaltyDelta ?? 0,
      softPenaltyBreakdown: value.softPenaltyBreakdown ?? [],
      coverageGaps: value.coverageGaps ?? [],
      coverage: value.coverage ?? [],
      newViolations: value.newViolations ?? [],
      resolvedViolations: value.resolvedViolations ?? []
    };
  }

  private cellKey(employeeId: string | null | undefined, date: string | null | undefined): string {
    return `${employeeId ?? ''}|${date ?? ''}`;
  }

  private getCell(employeeId: string | null | undefined, date: string | null | undefined): CellState | undefined {
    if (!employeeId || !date) return undefined;
    return this.cells().get(this.cellKey(employeeId, date));
  }

  private isCoverageRow(data: RosterRow | undefined): boolean {
    return Boolean(data?.isCoverageRow);
  }

  private normalizeDate(value: string | null | undefined): string | null {
    if (!value) return null;
    const text = String(value);
    const match = /^\d{4}-\d{2}-\d{2}/.exec(text);
    return match ? match[0] : text.slice(0, 10);
  }

  private cellSeverity(employeeId: string | undefined, date: string): 'hard' | 'soft' | null {
    if (!employeeId) return null;
    const entry = this.violationMap().get(this.cellKey(employeeId, date));
    if (!entry) return null;
    if (entry.hard.length > 0) return 'hard';
    if (entry.soft.length > 0) return 'soft';
    return null;
  }

  private coverageKeyState(key: string | undefined, date: string): 'under' | 'over' | 'ok' | 'none' {
    if (!key) return 'none';
    const status = this.coverageMap().get(date)?.get(key);
    if (!status) return 'none';
    if (status.assigned < status.required) return 'under';
    if (status.maximum !== null && status.maximum !== undefined && status.assigned > status.maximum) {
      return 'over';
    }
    return 'ok';
  }

  private coverageCellState(shiftCode: string | undefined, date: string): 'under' | 'over' | 'ok' | 'none' {
    if (!shiftCode) return 'none';
    let found = false;
    let over = false;
    for (const status of this.coverageMap().get(date)?.values() ?? []) {
      if (status.shiftType !== shiftCode) continue;
      found = true;
      if (status.assigned < status.required) return 'under';
      if (status.maximum !== null && status.maximum !== undefined && status.assigned > status.maximum) {
        over = true;
      }
    }
    if (!found) return 'none';
    return over ? 'over' : 'ok';
  }

  private isUnderCoveredCell(employeeId: string | undefined, date: string): boolean {
    const cell = this.getCell(employeeId, date);
    if (!cell?.shiftTypeCode) return false;
    return this.coverageCellState(cell.shiftTypeCode, date) === 'under';
  }

  private isDimmedByShiftView(employeeId: string | undefined, date: string): boolean {
    if (this.viewMode() !== 'shift' || !this.selectedShift()) return false;
    const code = this.getCell(employeeId, date)?.shiftTypeCode ?? '';
    return code !== this.selectedShift();
  }

  private formatCellValue(
    data: RosterRow | undefined,
    date: string,
    value: unknown
  ): string {
    if (this.isCoverageRow(data)) return String(value ?? '');
    const code = String(value ?? '');
    if (!code) return '—';
    const cell = this.getCell(data?.employeeId, date);
    return cell?.isLocked ? `${code} 📌` : code;
  }

  private cellMessages(employeeId: string | undefined, date: string): string[] {
    const messages: string[] = [];
    if (!employeeId) return messages;
    const entry = this.violationMap().get(this.cellKey(employeeId, date));
    if (entry) {
      for (const violation of [...entry.hard, ...entry.soft]) {
        messages.push(`${violation.ruleCode}: ${violation.message}`);
      }
    }
    const cell = this.getCell(employeeId, date);
    if (cell?.shiftTypeCode) {
      for (const status of this.coverageMap().get(date)?.values() ?? []) {
        if (status.shiftType !== cell.shiftTypeCode || status.assigned >= status.required) continue;
        const skill = status.skill ? ` (${status.skill})` : '';
        messages.push(
          `H1: ${cell.shiftTypeCode}${skill} on ${date} has ${status.assigned} assigned, minimum ${status.required}.`
        );
      }
    }
    return messages;
  }

  private cellTooltip(data: RosterRow, date: string): string | null {
    if (this.isCoverageRow(data)) {
      const shiftCode = data.shiftCode ?? '';
      const status = data.coverageKey
        ? this.coverageMap().get(date)?.get(data.coverageKey)
        : undefined;
      if (!status) return null;
      const skill = status.skill ? ` (${status.skill})` : '';
      const max = status.maximum !== null && status.maximum !== undefined
        ? `, maximum ${status.maximum}`
        : '';
      return `${shiftCode}${skill} coverage on ${date}: ${status.assigned} assigned, minimum ${status.required}${max}.`;
    }

    const messages = this.cellMessages(data.employeeId, date);
    const cell = this.getCell(data.employeeId, date);
    if (cell?.isLocked) messages.push('Locked assignment (fixed on re-solve).');
    if (cell?.comment) messages.push(`Comment: ${cell.comment}`);
    return messages.length > 0 ? messages.join(' • ') : null;
  }

  private focusGridCell(employeeId: string, date: string): void {
    const rows = this.displayedEmployees();
    const rowIndex = rows.findIndex(employee => employee.id === employeeId);
    if (rowIndex < 0) return;
    this.focusedCell.set({ employeeId, date });
    if (this.gridApi) {
      this.gridApi.ensureIndexVisible(rowIndex, 'middle');
      this.gridApi.ensureColumnVisible(date);
      this.gridApi.setFocusedCell(rowIndex, date);
    }
    this.gridWrapper?.nativeElement.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  }

  private cellElement(rowIndex: number, date: string): HTMLElement | null {
    const root = this.gridWrapper?.nativeElement;
    if (!root) return null;
    return root.querySelector(
      `.ag-row[row-index="${rowIndex}"] .ag-cell[col-id="${date}"]`
    );
  }

  private errorMessage(error: unknown, fallback: string): string {
    if (error instanceof HttpErrorResponse) {
      const body = error.error as { error?: unknown; message?: unknown } | null;
      if (typeof body?.error === 'string') return body.error;
      if (typeof body?.message === 'string') return body.message;
    }
    return fallback;
  }
}
