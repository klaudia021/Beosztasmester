import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../environments/environment';
import type { Observable } from 'rxjs';

export interface RuleParameterProperty {
  type: 'integer' | 'number' | 'string' | 'boolean' | 'array';
  title?: string;
  description?: string;
  default?: string | number | boolean;
  minimum?: number;
  maximum?: number;
  enum?: string[];
}

export interface RuleParameterSchema {
  type: 'object';
  properties: Record<string, RuleParameterProperty>;
  required?: string[];
}

export interface RuleType {
  code: string;
  key: string;
  name: string;
  paramsSchema: RuleParameterSchema;
  defaultSeverity: 'HARD' | 'SOFT';
  defaultIsHard: boolean;
  configurable: boolean;
  description: string;
  descriptionEn: string;
}

export interface Rule {
  id: string;
  departmentId: string;
  typeCode: string;
  scope: string;
  scopeRefId: string | null;
  isHard: boolean;
  weight: number;
  parametersJson: string;
  isActive: boolean;
}

export interface CreateRule {
  departmentId: string;
  typeCode: string;
  scope: string;
  scopeRefId: string | null;
  isHard: boolean;
  weight: number;
  parametersJson: string;
}

@Injectable({ providedIn: 'root' })
export class RuleCatalogService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = `${environment.apiUrl}/api`;

  getTypes(): Observable<RuleType[]> {
    return this.http.get<RuleType[]>(`${this.apiUrl}/rule-types`);
  }

  getRules(departmentId: string): Observable<Rule[]> {
    return this.http.get<Rule[]>(`${this.apiUrl}/rules`, {
      params: { departmentId }
    });
  }

  createRule(rule: CreateRule): Observable<Rule> {
    return this.http.post<Rule>(`${this.apiUrl}/rules`, rule);
  }

  toggleRule(id: string, isActive: boolean): Observable<void> {
    return this.http.patch<void>(`${this.apiUrl}/rules/${id}/toggle`, null, {
      params: { isActive }
    });
  }
}
