import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  Input,
  OnChanges,
  SimpleChanges,
  computed,
  inject,
  signal
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RosterVersionService } from '../roster-version.service';
import type { AssignmentChange, RosterDiff } from '../roster-version.service';
import type { RosterVersionSummary } from '../solver-run.service';

export interface DiffGridCell {
  before: string | null;
  after: string | null;
  changeType: string;
}

export interface DiffGridRow {
  employeeId: string;
  employeeName: string;
  cells: Record<string, DiffGridCell>;
}

export interface EmployeeDiffSummary {
  employeeId: string;
  employeeName: string;
  added: number;
  removed: number;
  modified: number;
  total: number;
}

export interface ShiftDiffSummary {
  code: string;
  before: number;
  after: number;
  total: number;
}

@Component({
  selector: 'app-version-compare',
  standalone: true,
  imports: [],
  templateUrl: './version-compare.html',
  styleUrl: './version-compare.css'
})
export class VersionCompare implements OnChanges {
  private readonly versionService = inject(RosterVersionService);
  private readonly destroyRef = inject(DestroyRef);
  private loadToken = 0;

  @Input() versions: RosterVersionSummary[] = [];
  @Input() versionAId: string | null = null;
  @Input() versionBId: string | null = null;

  readonly selectedA = signal('');
  readonly selectedB = signal('');
  readonly diff = signal<RosterDiff | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  readonly employeeSummaries = computed<EmployeeDiffSummary[]>(() => {
    const map = new Map<string, EmployeeDiffSummary>();
    for (const change of this.diff()?.changes ?? []) {
      const existing = map.get(change.employeeId) ?? {
        employeeId: change.employeeId,
        employeeName: change.employeeName?.trim() || change.employeeId,
        added: 0,
        removed: 0,
        modified: 0,
        total: 0
      };
      this.applyChangeCount(existing, change);
      map.set(change.employeeId, existing);
    }
    return [...map.values()].sort((left, right) =>
      left.employeeName.localeCompare(right.employeeName) ||
      left.employeeId.localeCompare(right.employeeId));
  });

  readonly shiftTypeSummaries = computed<ShiftDiffSummary[]>(() => {
    const map = new Map<string, ShiftDiffSummary>();
    for (const change of this.diff()?.changes ?? []) {
      const codes = new Set<string>();
      if (change.before) codes.add(change.before);
      if (change.after) codes.add(change.after);
      for (const code of codes) {
        const entry = map.get(code) ?? { code, before: 0, after: 0, total: 0 };
        if (change.before === code) entry.before++;
        if (change.after === code) entry.after++;
        entry.total++;
        map.set(code, entry);
      }
    }
    return [...map.values()].sort((left, right) => left.code.localeCompare(right.code));
  });

  readonly gridDates = computed<string[]>(() => {
    const dates = new Set<string>();
    for (const change of this.diff()?.changes ?? []) {
      dates.add(this.normaliseDate(change.date));
    }
    return [...dates].sort();
  });

  readonly gridRows = computed<DiffGridRow[]>(() => {
    const employees = new Map<string, string>();
    for (const change of this.diff()?.changes ?? []) {
      const name = change.employeeName?.trim() || change.employeeId;
      if (!employees.has(change.employeeId)) {
        employees.set(change.employeeId, name);
      } else if (employees.get(change.employeeId) === change.employeeId && name !== change.employeeId) {
        employees.set(change.employeeId, name);
      }
    }
    return [...employees.entries()]
      .sort(([leftId, leftName], [rightId, rightName]) =>
        leftName.localeCompare(rightName) || leftId.localeCompare(rightId))
      .map(([employeeId, employeeName]) => {
        const cells: Record<string, DiffGridCell> = {};
        for (const change of this.diff()?.changes ?? []) {
          if (change.employeeId !== employeeId) continue;
          cells[this.normaliseDate(change.date)] = {
            before: change.before,
            after: change.after,
            changeType: change.changeType
          };
        }
        return { employeeId, employeeName, cells };
      });
  });

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['versions']) {
      if (!this.selectedA() || !this.versions.some(version => version.id === this.selectedA())) {
        this.selectedA.set(this.versions[1]?.id ?? this.versions[0]?.id ?? '');
      }
      if (!this.selectedB() || !this.versions.some(version => version.id === this.selectedB())) {
        this.selectedB.set(this.versions[0]?.id ?? '');
      }
    }
    if (changes['versionAId'] && this.versionAId) {
      this.selectedA.set(this.versionAId);
    }
    if (changes['versionBId'] && this.versionBId) {
      this.selectedB.set(this.versionBId);
    }
    if (changes['versions'] || changes['versionAId'] || changes['versionBId']) {
      this.loadDiff();
    }
  }

  selectVersionA(event: Event): void {
    this.selectedA.set((event.currentTarget as HTMLSelectElement).value);
    this.loadDiff();
  }

  selectVersionB(event: Event): void {
    this.selectedB.set((event.currentTarget as HTMLSelectElement).value);
    this.loadDiff();
  }

  swapVersions(): void {
    const a = this.selectedA();
    this.selectedA.set(this.selectedB());
    this.selectedB.set(a);
    this.loadDiff();
  }

  loadDiff(): void {
    const versionAId = this.selectedA();
    const versionBId = this.selectedB();
    const token = ++this.loadToken;
    if (!versionAId || !versionBId) {
      this.diff.set(null);
      this.loading.set(false);
      this.error.set(null);
      return;
    }

    this.loading.set(true);
    this.error.set(null);
    this.versionService
      .compareVersions(versionAId, versionBId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: diff => {
          if (token !== this.loadToken) return;
          this.diff.set(diff);
          this.loading.set(false);
        },
        error: (error: unknown) => {
          if (token !== this.loadToken) return;
          this.diff.set(null);
          this.loading.set(false);
          this.error.set(this.errorMessage(error));
        }
      });
  }

  cellFor(row: DiffGridRow, date: string): DiffGridCell | null {
    return row.cells[date] ?? null;
  }

  diffCellClass(cell: DiffGridCell): string {
    return `diff-cell diff-${cell.changeType.toLowerCase().replace(/\s+/g, '-')}`;
  }

  diffCellLabel(cell: DiffGridCell, date: string): string {
    return `${cell.changeType} on ${date}: ${cell.before ?? 'none'} to ${cell.after ?? 'none'}`;
  }

  diffCellText(cell: DiffGridCell): string {
    return `${cell.before ?? '—'} → ${cell.after ?? '—'}`;
  }

  versionOptionLabel(version: RosterVersionSummary): string {
    return `Version ${version.versionNumber} · ${this.statusLabel(version.status)} · ${version.createdBy || 'unknown'}`;
  }

  private statusLabel(status: string): string {
    switch ((status ?? '').trim().toUpperCase()) {
      case 'DRAFT':
        return 'Draft';
      case 'PENDING_APPROVAL':
        return 'Pending approval';
      case 'PUBLISHED':
        return 'Published';
      case 'ARCHIVED':
        return 'Archived';
      default:
        return status;
    }
  }

  private applyChangeCount(entry: EmployeeDiffSummary, change: AssignmentChange): void {
    switch ((change.changeType ?? '').toLowerCase()) {
      case 'added':
        entry.added++;
        break;
      case 'removed':
        entry.removed++;
        break;
      default:
        entry.modified++;
        break;
    }
    entry.total++;
  }

  private normaliseDate(date: string): string {
    return (date ?? '').slice(0, 10);
  }

  private errorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      const body = error.error as { error?: unknown } | null;
      if (typeof body?.error === 'string' && body.error.trim()) {
        return body.error;
      }
    }
    return 'Could not compare the selected versions.';
  }
}
