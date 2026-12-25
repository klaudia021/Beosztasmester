import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, takeUntil } from 'rxjs';
import { environment } from '../../environments/environment';
import { SolverRunService } from './solver-run.service';
import type {
  RosterVersion,
  RosterVersionSummary,
  SolverId,
  SolverRunStatus,
  SolverRunStatusCode
} from './solver-run.service';
import type { Assignment } from './roster.types';
export type { Assignment } from './roster.types';

export interface HorizonSummary {
  id: string;
  departmentId: string;
  start: string;
  end: string;
  orgUnitName: string;
  status: 'DRAFT' | 'ACTIVE' | 'PUBLISHED' | 'CLOSED' | 'ARCHIVED';
  hasDraftRoster: boolean;
  hasActiveSolverRun: boolean;
}

export interface HorizonFilters {
  startDate?: string;
  endDate?: string;
  status?: HorizonSummary['status'];
}

export interface HorizonDemand {
  id: string;
  departmentId: string;
  date: string;
  shiftTypeId: string;
  shiftTypeCode: string | null;
  requiredSkillId: string | null;
  requiredSkillCode: string | null;
  requiredSkillName: string | null;
  minEmployees: number;
  maxEmployees: number | null;
}

export interface ObjectiveSample {
  elapsedSec: number;
  objective: number;
}

@Injectable({ providedIn: 'root' })
export class RosterService {
  private readonly http = inject(HttpClient);
  private readonly solverRunService = inject(SolverRunService);
  private readonly destroyRef = inject(DestroyRef);
  private pollStop$?: Subject<void>;
  private readonly horizonListRefreshSubject = new Subject<void>();
  private readonly scrollToVersionsSubject = new Subject<void>();

  readonly horizonListRefresh$ = this.horizonListRefreshSubject.asObservable();
  readonly scrollToVersions$ = this.scrollToVersionsSubject.asObservable();
  readonly status = signal<SolverRunStatusCode | 'idle'>('idle');
  readonly latestRun = signal<SolverRunStatus | null>(null);
  readonly activeRunId = signal<string | null>(null);
  readonly activeHorizonId = signal<string | null>(null);
  readonly timeLimitSeconds = signal(120);
  readonly solverId = signal<SolverId>('cpsat');
  readonly objectiveHistory = signal<ObjectiveSample[]>([]);
  readonly roster = signal<Assignment[] | null>(null);
  readonly isDemo = signal(false);
  readonly runError = signal<string | null>(null);
  readonly rosterError = signal<string | null>(null);
  readonly versions = signal<RosterVersionSummary[]>([]);
  readonly versionsLoading = signal(false);
  readonly versionError = signal<string | null>(null);
  readonly selectedRosterVersionId = signal<string | null>(null);
  readonly selectedRosterVersion = signal<RosterVersion | null>(null);
  readonly isBusy = computed(() => this.status() === 'QUEUED' || this.status() === 'RUNNING');

  listHorizons(filters: HorizonFilters = {}) {
    let params = new HttpParams();
    if (filters.startDate) params = params.set('startDate', filters.startDate);
    if (filters.endDate) params = params.set('endDate', filters.endDate);
    if (filters.status) params = params.set('status', filters.status);
    return this.http.get<HorizonSummary[]>(`${environment.apiUrl}/api/horizons`, { params });
  }

  deleteHorizon(horizonId: string) {
    return this.http.delete<void>(`${environment.apiUrl}/api/horizons/${horizonId}`);
  }

  listDemands(departmentId: string, fromDate: string, toDate: string) {
    return this.http.get<HorizonDemand[]>(`${environment.apiUrl}/api/demands`, {
      params: { departmentId, fromDate, toDate }
    });
  }

  setTimeLimitSeconds(seconds: number): void {
    if (Number.isSafeInteger(seconds) && seconds > 0) {
      this.timeLimitSeconds.set(seconds);
    }
  }

  setSolverId(solverId: SolverId): void {
    this.solverId.set(solverId);
  }

  generate(horizonId: string): void {
    if (this.isBusy()) return;

    this.stopPolling();
    this.activeHorizonId.set(horizonId);
    this.activeRunId.set(null);
    this.status.set('QUEUED');
    this.latestRun.set(null);
    this.objectiveHistory.set([]);
    this.roster.set(null);
    this.isDemo.set(false);
    this.runError.set(null);
    this.rosterError.set(null);
    this.selectedRosterVersionId.set(null);
    this.selectedRosterVersion.set(null);
    this.refreshVersions(false);

    this.solverRunService
      .startRun(horizonId, this.timeLimitSeconds(), this.solverId())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: response => {
          this.activeRunId.set(response.runId);
          this.horizonListRefreshSubject.next();
          this.startPolling(response.runId);
        },
        error: error => this.failRun(this.errorMessage(error))
      });
  }

  retryRun(): void {
    const horizonId = this.activeHorizonId();
    if (horizonId) this.generate(horizonId);
  }

  cancelRun(): void {
    const runId = this.activeRunId();
    if (!runId || !this.isBusy()) return;

    this.stopPolling();
    this.runError.set(null);
    this.solverRunService
      .cancelRun(runId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: response => this.applyRunStatus(response),
        error: error => {
          this.runError.set(this.errorMessage(error));
          this.startPolling(runId);
        }
      });
  }

  showHorizonVersions(horizonId: string): void {
    if (this.isBusy()) return;

    this.stopPolling();
    this.activeHorizonId.set(horizonId);
    this.activeRunId.set(null);
    this.status.set('idle');
    this.latestRun.set(null);
    this.objectiveHistory.set([]);
    this.roster.set(null);
    this.isDemo.set(false);
    this.runError.set(null);
    this.selectedRosterVersionId.set(null);
    this.selectedRosterVersion.set(null);
    this.refreshVersions(true);
    this.scrollToVersionsSubject.next();
  }

  selectRosterVersion(versionId: string): void {
    this.selectedRosterVersionId.set(versionId);
    this.selectedRosterVersion.set(null);
    this.roster.set(null);
    this.rosterError.set(null);

    this.solverRunService
      .getVersion(versionId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: version => {
          if (this.selectedRosterVersionId() !== version.id) return;
          this.selectedRosterVersion.set(version);
          this.roster.set(version.assignments.map(assignment => ({
            employeeId: assignment.employeeId,
            employeeName: assignment.employeeName,
            date: assignment.date.slice(0, 10),
            shiftType: assignment.shiftTypeCode ?? 'UNKNOWN'
          })));
        },
        error: error => this.rosterError.set(this.errorMessage(error))
      });
  }

  /**
   * Opens a specific saved version in the roster grid, used by the version
   * history / compare pages' "Open" action.
   */
  openRosterVersion(horizonId: string, versionId: string): void {
    this.stopPolling();
    this.activeHorizonId.set(horizonId);
    this.activeRunId.set(null);
    this.status.set('idle');
    this.latestRun.set(null);
    this.objectiveHistory.set([]);
    this.roster.set(null);
    this.isDemo.set(false);
    this.runError.set(null);
    this.refreshVersions(false);
    this.selectRosterVersion(versionId);
    this.scrollToVersionsSubject.next();
  }

  private startPolling(runId: string): void {
    this.stopPolling();
    const stop$ = new Subject<void>();
    this.pollStop$ = stop$;

    this.solverRunService
      .pollRun(runId)
      .pipe(
        takeUntil(stop$),
        takeUntilDestroyed(this.destroyRef)
      )
      .subscribe({
        next: response => this.applyRunStatus(response),
        error: error => this.failRun(this.errorMessage(error))
      });
  }

  private applyRunStatus(response: SolverRunStatus): void {
    this.latestRun.set(response);
    this.status.set(response.status);
    this.isDemo.set(response.isDemo);
    this.runError.set(response.status === 'FAILED' ? response.error : null);

    if (response.status !== 'QUEUED' && response.status !== 'RUNNING') {
      this.horizonListRefreshSubject.next();
    }

    if (response.bestObjective !== null && Number.isFinite(response.bestObjective)) {
      this.objectiveHistory.update(history => [
        ...history,
        { elapsedSec: response.elapsedSec, objective: response.bestObjective! }
      ]);
    }

    if (response.rosterVersionId) {
      this.selectedRosterVersionId.set(response.rosterVersionId);
      this.selectRosterVersion(response.rosterVersionId);
      this.refreshVersions(false);
      this.scrollToVersionsSubject.next();
    }
  }

  private refreshVersions(selectLatest: boolean): void {
    const horizonId = this.activeHorizonId();
    if (!horizonId) return;

    this.versionsLoading.set(true);
    this.versionError.set(null);
    this.solverRunService
      .listVersions(horizonId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: versions => {
          if (this.activeHorizonId() !== horizonId) return;
          this.versions.set(versions);
          this.versionsLoading.set(false);
          if (selectLatest && versions.length > 0) {
            this.selectRosterVersion(versions[0].id);
          }
        },
        error: error => {
          this.versionsLoading.set(false);
          this.versionError.set(this.errorMessage(error));
        }
      });
  }

  private failRun(message: string): void {
    this.status.set('FAILED');
    this.runError.set(message);
    this.latestRun.update(run => run
      ? { ...run, status: 'FAILED', error: message }
      : null);
  }

  private stopPolling(): void {
    this.pollStop$?.next();
    this.pollStop$?.complete();
    this.pollStop$ = undefined;
  }

  private errorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      const body = error.error as { error?: unknown } | null;
      if (typeof body?.error === 'string') return body.error;
    }
    return 'The solver request failed. Please try again.';
  }
}
