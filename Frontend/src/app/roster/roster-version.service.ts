import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import type { ValidationResult } from './roster-edit.service';
import type { RosterVersion, RosterVersionSummary } from './solver-run.service';

export interface RosterDiffSummary {
  added: number;
  removed: number;
  modified: number;
  unchanged: number;
  totalChanges: number;
  totalCells: number;
  versionACells: number;
  versionBCells: number;
}

export interface AssignmentChange {
  employeeId: string;
  employeeName?: string | null;
  date: string;
  oldShiftTypeId?: string | null;
  newShiftTypeId?: string | null;
  before: string | null;
  after: string | null;
  changeType: 'Added' | 'Removed' | 'Modified' | string;
}

export interface RosterDiff {
  versionAId: string;
  versionBId: string;
  summary: RosterDiffSummary;
  changes: AssignmentChange[];
}

export interface AuditEntry {
  id: string;
  entity: string;
  entityId: string;
  action: string;
  userId: string;
  timestamp: string;
  changeJson: string;
  comment: string | null;
}

export interface PublishRequest {
  force: boolean;
  reason?: string;
}

@Injectable({ providedIn: 'root' })
export class RosterVersionService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = `${environment.apiUrl}/api`;

  listVersions(horizonId: string): Observable<RosterVersionSummary[]> {
    return this.http.get<RosterVersionSummary[]>(
      `${this.apiUrl}/rosters/horizon/${horizonId}`
    );
  }

  getVersion(versionId: string): Observable<RosterVersion> {
    return this.http.get<RosterVersion>(`${this.apiUrl}/rosters/${versionId}`);
  }

  deleteVersion(versionId: string): Observable<void> {
    return this.http.delete<void>(`${this.apiUrl}/rosters/${versionId}`);
  }

  createNewVersion(
    versionId: string,
    createdBy = 'Planner',
    comment?: string
  ): Observable<RosterVersion> {
    let params = new HttpParams().set('createdBy', createdBy);
    if (comment?.trim()) params = params.set('comment', comment.trim());
    return this.http.post<RosterVersion>(
      `${this.apiUrl}/rosters/${versionId}/new-version`,
      null,
      { params }
    );
  }

  submitForApproval(versionId: string, reason?: string): Observable<RosterVersion> {
    return this.postTransition(
      `${this.apiUrl}/rosters/${versionId}/submit`,
      reason
    );
  }

  returnToDraft(versionId: string, reason?: string): Observable<RosterVersion> {
    return this.postTransition(
      `${this.apiUrl}/rosters/${versionId}/return-to-draft`,
      reason
    );
  }

  publishVersion(versionId: string, request: PublishRequest): Observable<RosterVersion> {
    return this.http.post<RosterVersion>(
      `${this.apiUrl}/rosters/${versionId}/publish`,
      {
        force: Boolean(request.force),
        reason: request.reason?.trim() || null
      }
    );
  }

  archiveVersion(versionId: string, reason?: string): Observable<RosterVersion> {
    return this.postTransition(
      `${this.apiUrl}/rosters/${versionId}/archive`,
      reason
    );
  }

  validateVersion(versionId: string): Observable<ValidationResult> {
    return this.http.post<ValidationResult>(
      `${this.apiUrl}/rosters/${versionId}/validate`,
      null
    );
  }

  compareVersions(versionAId: string, versionBId: string): Observable<RosterDiff> {
    return this.http.get<RosterDiff>(
      `${this.apiUrl}/rosters/${versionAId}/diff/${versionBId}`
    );
  }

  listAudit(
    entity?: string,
    entityId?: string,
    action?: string
  ): Observable<AuditEntry[]> {
    let params = new HttpParams();
    if (entity) params = params.set('entity', entity);
    if (entityId) params = params.set('entityId', entityId);
    if (action) params = params.set('action', action);
    return this.http.get<AuditEntry[]>(`${this.apiUrl}/audit`, { params });
  }

  private postTransition(url: string, reason?: string): Observable<RosterVersion> {
    let params = new HttpParams();
    if (reason?.trim()) params = params.set('reason', reason.trim());
    return this.http.post<RosterVersion>(url, null, { params });
  }
}
