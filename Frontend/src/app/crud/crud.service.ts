import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, map, throwError } from 'rxjs';
import { environment } from '../../environments/environment';
import { ENTITIES } from './entity-config';
import type { Option } from './entity-config';

export interface EntityRecord {
    id: string;
    [key: string]: unknown;
}

@Injectable({ providedIn: 'root' })
export class CrudService {
    private readonly http = inject(HttpClient);

    private url(entity: string): string {
        return `${environment.apiUrl}/api/${entity}`;
    }

    list(entity: string, filters?: Record<string, string>): Observable<EntityRecord[]> {
        return this.http.get<EntityRecord[]>(this.url(entity), { params: filters });
    }

    get(entity: string, id: string): Observable<EntityRecord> {
        return this.http.get<EntityRecord>(`${this.url(entity)}/${id}`);
    }

    create(entity: string, body: Record<string, unknown>): Observable<EntityRecord> {
        return this.http.post<EntityRecord>(this.url(entity), body);
    }

    update(entity: string, id: string, body: Record<string, unknown>): Observable<EntityRecord> {
        return this.http.put<EntityRecord>(`${this.url(entity)}/${id}`, body);
    }

    remove(entity: string, id: string): Observable<void> {
        return this.http.delete<void>(`${this.url(entity)}/${id}`);
    }

    // Turns a list of records into dropdown choices: { value: id, label: name }
    options(entity: string): Observable<Option[]> {
        const config = ENTITIES[entity];
        if (!config) return throwError(() => new Error(`Unknown entity: ${entity}`));

        return this.list(config.key).pipe(
            map(rows => rows.map(row => {
                const label = row[config.labelField];
                return {
                    value: row.id,
                    label: typeof label === 'string' && label.trim() ? label : 'Unnamed record'
                };
            }))
        );
    }
}