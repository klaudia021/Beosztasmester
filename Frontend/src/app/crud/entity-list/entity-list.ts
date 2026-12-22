import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  Injector,
  inject,
  signal,
  ViewChild
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import type { ParamMap } from '@angular/router';
import { combineLatest } from 'rxjs';
import { CrudService } from '../crud.service';
import type { EntityRecord } from '../crud.service';
import { ENTITIES } from '../entity-config';
import type { EntityConfig, FieldConfig, Option } from '../entity-config';

@Component({
  selector: 'app-entity-list',
  standalone: true,
  imports: [RouterLink],
  templateUrl: './entity-list.html',
  styleUrl: './entity-list.css'
})
export class EntityList {
  private readonly route = inject(ActivatedRoute);
  private readonly crud = inject(CrudService);
  private readonly injector = inject(Injector);

  config = signal<EntityConfig | null>(null);
  rows = signal<EntityRecord[]>([]);
  options = signal<Record<string, Option[]>>({});
  loading = signal(false);
  error = signal<string | null>(null);
  pendingDelete = signal<EntityRecord | null>(null);
  deleting = signal(false);
  deleteError = signal<string | null>(null);
  highlightedRowId = signal<string | null>(null);

  @ViewChild('deleteDialog') private deleteDialog?: ElementRef<HTMLDialogElement>;

  columns = computed(() => this.config()?.fields.filter(field => !field.hideInList) ?? []);
  deleteName = computed(() => {
    const config = this.config();
    const record = this.pendingDelete();
    return config && record ? String(record[config.labelField] ?? 'Unnamed record') : '';
  });

  constructor() {
    // Runs now, and again whenever the entity or the query filters change.
    combineLatest([this.route.paramMap, this.route.queryParamMap]).subscribe(
      ([params, query]) => this.load(params.get('entity'), query)
    );
  }

  private load(entityKey: string | null, query: ParamMap) {
    const config: EntityConfig | undefined = entityKey ? ENTITIES[entityKey] : undefined;
    this.config.set(config ?? null);
    this.rows.set([]);
    this.options.set({});
    this.error.set(null);
    this.loading.set(false);
    this.highlightedRowId.set(query.get('unavailabilityId'));
    if (!config) return;

    // The unavailability list can be linked from the infeasibility panel
    // with an employee filter and a row to highlight.
    const employeeId = query.get('employeeId');
    const filters = config.key === 'unavailabilities' && employeeId
      ? { employeeId }
      : undefined;

    this.loading.set(true);
    this.crud.list(config.key, filters).subscribe({
      next: rows => {
        this.rows.set(rows);
        this.loading.set(false);
        this.focusHighlightedRow();
      },
      error: () => {
        this.error.set('Could not load records. Is the backend running?');
        this.loading.set(false);
      }
    });

    // For reference fields we load the related records so we can show names instead of IDs
    for (const field of config.fields) {
      if (field.ref) {
        this.crud.options(field.ref).subscribe({
          next: options => this.options.update(map => ({ ...map, [field.key]: options })),
          error: error => {
            console.error(`Could not load ${field.ref} options:`, error);
            this.error.set('Could not load records. Is the backend running?');
          }
        });
      }
    }
  }

  private focusHighlightedRow(): void {
    const rowId = this.highlightedRowId();
    if (!rowId) return;

    afterNextRender(() => {
      document.getElementById(`row-${rowId}`)?.scrollIntoView({
        behavior: 'smooth',
        block: 'center'
      });
    }, { injector: this.injector });
  }

  display(row: EntityRecord, field: FieldConfig): string {
    const value = row[field.key];
    if (value === null || value === undefined || value === '') return '—';

    switch (field.type) {
      case 'checkbox':
        return Boolean(value) ? 'Yes' : 'No';
      case 'ref': {
        const name = row[this.nameField(field.key)];
        return typeof name === 'string' && name.trim()
          ? name
          : this.labelFor(field.key, String(value));
      }
      case 'multiref': {
        const names = row[this.nameField(field.key)];
        if (Array.isArray(names) && names.every(name => typeof name === 'string')) {
          return names.join(', ') || '—';
        }
        if (!Array.isArray(value)) return '—';
        return value.map(item => this.labelFor(field.key, String(item))).join(', ') || '—';
      }
      default:
        return String(value);
    }
  }

  private labelFor(fieldKey: string, value: string): string {
    const option = this.options()[fieldKey]?.find(o => o.value === value);
    return option?.label ?? 'Unknown record';
  }

  private nameField(fieldKey: string): string {
    return fieldKey.endsWith('Ids')
      ? `${fieldKey.slice(0, -3)}Names`
      : `${fieldKey.slice(0, -2)}Name`;
  }

  openDeleteDialog(record: EntityRecord): void {
    this.pendingDelete.set(record);
    this.deleteError.set(null);
    this.deleteDialog?.nativeElement.showModal();
  }

  cancelDelete(): void {
    if (!this.deleting()) {
      this.deleteDialog?.nativeElement.close();
    }
  }

  preventCancelWhileDeleting(event: Event): void {
    if (this.deleting()) {
      event.preventDefault();
    }
  }

  onDeleteDialogClosed(): void {
    this.pendingDelete.set(null);
    this.deleteError.set(null);
    this.deleting.set(false);
  }

  confirmDelete(): void {
    const config = this.config();
    const record = this.pendingDelete();
    if (!config || !record || this.deleting()) return;

    this.deleting.set(true);
    this.crud.remove(config.key, record.id).subscribe({
      next: () => {
        this.rows.update(rows => rows.filter(row => row.id !== record.id));
        this.deleteDialog?.nativeElement.close();
      },
      error: (error: HttpErrorResponse) => {
        console.error('Deleting record failed:', error);
        this.deleteError.set(error.status === 409
          ? 'This record is still referenced and cannot be deleted.'
          : 'Deleting failed. Please try again.');
        this.deleting.set(false);
      }
    });
  }
}