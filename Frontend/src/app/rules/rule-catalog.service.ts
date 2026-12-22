import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { environment } from '../../environments/environment';
import type { Observable } from 'rxjs';

export interface RuleParameterProperty {
  type: 'integer' | 'number' | 'string' | 'boolean' | 'array' | 'object';
  title?: string;
  description?: string;
  format?: string;
  'x-picker'?: string;
  default?: string | number | boolean | string[] | Record<string, unknown>;
  minimum?: number;
  maximum?: number;
  enum?: Array<string | number | boolean>;
  items?: {
    type?: string;
    enum?: Array<string | number | boolean>;
    'x-picker'?: string;
  };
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

export type ParsedRuleDraft = CreateRule;

export interface ParseRuleResponse {
  needsClarification: boolean;
  clarificationQuestion: string | null;
  humanReadableDescription: string;
  extractedRule: ParsedRuleDraft | null;
}

@Injectable({ providedIn: 'root' })
export class RuleCatalogService {
  private readonly http = inject(HttpClient);
  private readonly apiUrl = `${environment.apiUrl}/api`;

  getTypes(): Observable<RuleType[]> {
    return this.http.get<RuleType[]>(`${this.apiUrl}/rule-types`);
  }

  getRules(departmentId: string, isActiveOnly = false): Observable<Rule[]> {
    const params: Record<string, string> = { departmentId };
    if (isActiveOnly) params['isActiveOnly'] = 'true';
    return this.http.get<Rule[]>(`${this.apiUrl}/rules`, { params });
  }

  createRule(rule: CreateRule): Observable<Rule> {
    return this.http.post<Rule>(`${this.apiUrl}/rules`, rule);
  }

  updateRule(id: string, rule: CreateRule): Observable<void> {
    return this.http.put<void>(`${this.apiUrl}/rules/${id}`, rule);
  }

  toggleRule(id: string, isActive: boolean): Observable<void> {
    return this.http.patch<void>(`${this.apiUrl}/rules/${id}/toggle`, null, {
      params: { isActive }
    });
  }

  parseRule(departmentId: string, naturalText: string): Observable<ParseRuleResponse> {
    return this.http.post<ParseRuleResponse>(`${this.apiUrl}/rules/parse`, {
      departmentId,
      naturalText
    });
  }
}
