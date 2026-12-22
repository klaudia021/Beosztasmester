import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import type { Observable } from 'rxjs';
import { environment } from '../../environments/environment';

export interface RuleViolation {
  ruleCode: string;
  ruleTypeCode: string;
  ruleKey: string;
  severity: 'HARD' | 'SOFT' | string;
  message: string;
  employeeId: string | null;
  affectedEmployeeId?: string | null;
  date: string | null;
  affectedDate?: string | null;
  shift: string | null;
  penalty: number;
}

export interface SoftPenalty {
  ruleCode: string;
  ruleKey: string;
  penalty: number;
}

export interface CoverageGap {
  date: string;
  shiftType: string;
  skill: string | null;
  required: number;
  assigned: number;
}

export interface CoverageStatus {
  date: string;
  shiftType: string;
  skill: string | null;
  required: number;
  maximum: number | null;
  assigned: number;
}

export interface ValidationResult {
  isValid: boolean;
  violations: RuleViolation[];
  hardViolations: RuleViolation[];
  softViolations: RuleViolation[];
  totalSoftPenalty: number;
  penaltyDelta: number;
  softPenaltyBreakdown: SoftPenalty[];
  coverageGaps: CoverageGap[];
  coverage: CoverageStatus[];
  newViolations: RuleViolation[];
  resolvedViolations: RuleViolation[];
  fullValidation?: ValidationResult | null;
}

export interface PatchAssignmentRequest {
  employeeId: string;
  date: string;
  shiftTypeId: string | null;
  isLocked?: boolean | null;
  comment?: string | null;
}

@Injectable({ providedIn: 'root' })
export class RosterEditService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = `${environment.apiUrl}/api`;

  validateVersion(versionId: string): Observable<ValidationResult> {
    return this.http.post<ValidationResult>(
      `${this.apiUrl}/rosters/${versionId}/validate`,
      null
    );
  }

  patchAssignments(
    versionId: string,
    changes: PatchAssignmentRequest[]
  ): Observable<ValidationResult> {
    return this.http.patch<ValidationResult>(
      `${this.apiUrl}/rosters/${versionId}/assignments`,
      changes
    );
  }
}
