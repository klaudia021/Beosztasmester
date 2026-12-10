import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, switchMap, takeWhile, timer } from 'rxjs';
import { environment } from '../../environments/environment';

export type SolverRunStatusCode =
  | 'QUEUED'
  | 'RUNNING'
  | 'DONE'
  | 'FEASIBLE_TIMEOUT'
  | 'INFEASIBLE'
  | 'CANCELLED'
  | 'FAILED';

export interface SolverRunStatus {
  status: SolverRunStatusCode;
  horizonId: string | null;
  elapsedSec: number;
  bestObjective: number | null;
  lowerBound: number | null;
  gapPercent: number | null;
  rosterVersionId: string | null;
  quality: 'OPTIMAL' | 'FEASIBLE' | 'NONE';
  isDemo: boolean;
  error: string | null;
}

export interface RosterVersionSummary {
  id: string;
  horizonId: string;
  versionNumber: number;
  status: string;
  createdAt: string;
  createdBy: string;
  objectiveValue: number | null;
  source: string;
}

export interface RosterVersionAssignment {
  id: string;
  rosterVersionId: string;
  employeeId: string;
  employeeName: string | null;
  date: string;
  shiftTypeId: string;
  shiftTypeCode: string | null;
  isLocked: boolean;
  source: string;
}

export interface RosterVersion extends RosterVersionSummary {
  solutionMetadataJson: string | null;
  assignments: RosterVersionAssignment[];
}

const terminalStatuses = new Set<SolverRunStatusCode>([
  'DONE',
  'FEASIBLE_TIMEOUT',
  'INFEASIBLE',
  'CANCELLED',
  'FAILED'
]);

@Injectable({ providedIn: 'root' })
export class SolverRunService {
  private readonly http = inject(HttpClient);

  startRun(horizonId: string, timeLimitSeconds: number): Observable<{ runId: string }> {
    return this.http.post<{ runId: string }>(
      `${environment.apiUrl}/api/horizons/${horizonId}/solve`,
      { timeLimitSeconds }
    );
  }

  pollRun(runId: string): Observable<SolverRunStatus> {
    return timer(0, 1500).pipe(
      switchMap(() =>
        this.http.get<SolverRunStatus>(`${environment.apiUrl}/api/solver-runs/${runId}`)
      ),
      takeWhile(response => !terminalStatuses.has(response.status), true)
    );
  }

  cancelRun(runId: string): Observable<SolverRunStatus> {
    return this.http.delete<SolverRunStatus>(`${environment.apiUrl}/api/solver-runs/${runId}`);
  }

  listVersions(horizonId: string): Observable<RosterVersionSummary[]> {
    return this.http.get<RosterVersionSummary[]>(
      `${environment.apiUrl}/api/rosters/horizon/${horizonId}`
    );
  }

  getVersion(versionId: string): Observable<RosterVersion> {
    return this.http.get<RosterVersion>(`${environment.apiUrl}/api/rosters/${versionId}`);
  }
}
