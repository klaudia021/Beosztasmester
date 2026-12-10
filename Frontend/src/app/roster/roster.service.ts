import { Injectable, inject, signal } from '@angular/core';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Observable, interval, switchMap, takeWhile } from 'rxjs';
import { environment } from '../../environments/environment';

export interface Assignment {
  employeeId: string;
  employeeName?: string | null;
  date: string;
  shiftType: string;
}

export interface HorizonSummary {
  id: string;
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

interface StatusResponse {
  status: 'QUEUED' | 'RUNNING' | 'DONE' | 'FEASIBLE_TIMEOUT' | 'INFEASIBLE' | 'CANCELLED' | 'FAILED';
  roster?: Assignment[];
  rosterVersionId?: string | null;
}

const terminalStatuses = new Set<StatusResponse['status']>([
  'DONE',
  'FEASIBLE_TIMEOUT',
  'INFEASIBLE',
  'CANCELLED',
  'FAILED'
]);

@Injectable({ providedIn: 'root' })
export class RosterService {
  private readonly http = inject(HttpClient);

  status = signal<string>('idle');
  roster = signal<Assignment[] | null>(null);

  listHorizons(filters: HorizonFilters = {}): Observable<HorizonSummary[]> {
    let params = new HttpParams();
    if (filters.startDate) params = params.set('startDate', filters.startDate);
    if (filters.endDate) params = params.set('endDate', filters.endDate);
    if (filters.status) params = params.set('status', filters.status);
    return this.http.get<HorizonSummary[]>(`${environment.apiUrl}/api/horizons`, { params });
  }

  deleteHorizon(horizonId: string): Observable<void> {
    return this.http.delete<void>(`${environment.apiUrl}/api/horizons/${horizonId}`);
  }

  solve(horizonId: string) {
    return this.http.post<{ runId: string }>(
      `${environment.apiUrl}/api/horizons/${horizonId}/solve`,
      {}
    );
  }

  generate(horizonId: string): void {
    if (this.status() === 'QUEUED' || this.status() === 'RUNNING') return;

    this.status.set('QUEUED');
    this.roster.set(null);
    console.log('Starting roster generation...');

    this.solve(horizonId).subscribe({
      next: response => {
        console.log('Solver run started.');
        this.startPolling(response.runId);
      },
      error: error => {
        console.error('Roster generation failed:', error);
        this.status.set('FAILED');
      }
    });
  }

  startPolling(runId: string): void {
    console.log('Starting to poll solver status.');

    interval(1500)
      .pipe(
        switchMap(() =>
          this.http.get<StatusResponse>(`${environment.apiUrl}/api/solver-runs/${runId}`)
        ),
        takeWhile(response => !terminalStatuses.has(response.status), true)
      )
      .subscribe({
        next: response => {
          console.log('Poll response:', response.status);
          this.status.set(response.status);
          if (response.rosterVersionId) {
            console.log('Roster received.');
            this.roster.set(response.roster ?? null);
          }
        },
        error: error => {
          console.error('Polling failed:', error);
          this.status.set('FAILED');
        }
      });
  }
}