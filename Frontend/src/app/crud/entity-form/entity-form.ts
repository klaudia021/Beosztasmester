import { Component, computed, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import type { ValidatorFn } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { CrudService } from '../crud.service';
import type { EntityRecord } from '../crud.service';
import { ENTITIES } from '../entity-config';
import type { EntityConfig, FieldConfig, Option } from '../entity-config';

@Component({
  selector: 'app-entity-form',
  standalone: true,
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './entity-form.html'
})
export class EntityForm {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly crud = inject(CrudService);

  config = signal<EntityConfig | null>(null);
  recordId = signal<string | null>(null);   // null = create mode, a value = edit mode
  isEdit = computed(() => this.recordId() !== null);

  form: FormGroup = new FormGroup({});
  options = signal<Record<string, Option[]>>({});
  loading = signal(false);
  saving = signal(false);
  error = signal<string | null>(null);

  constructor() {
    this.route.paramMap.subscribe(params => this.init(params.get('entity'), params.get('id')));
  }

  private init(entityKey: string | null, id: string | null) {
    const config: EntityConfig | undefined = entityKey ? ENTITIES[entityKey] : undefined;
    this.config.set(config ?? null);
    this.recordId.set(id);
    this.options.set({});
    this.error.set(null);
    if (!config) return;

    // 1. Build one form control per field in the config
    const controls: Record<string, FormControl> = {};
    for (const field of config.fields) {
      const validators: ValidatorFn[] = [];
      if (field.required) validators.push(Validators.required);
      if (field.min !== undefined) validators.push(Validators.min(field.min));
      if (config.key === 'org-units' && field.key === 'parentId' && id) {
        validators.push(control => control.value === id ? { selfParent: true } : null);
      }
      controls[field.key] = new FormControl(this.emptyValue(field), validators);
    }
    this.form = new FormGroup(controls);

    // 2. Load the choices for dropdowns / checkbox lists
    for (const field of config.fields) {
      if (field.ref) {
        this.crud.options(field.ref).subscribe({
          next: options => {
            const visible = field.ref === config.key && id
              ? options.filter(option => option.value !== id)
              : options;
            this.options.update(map => ({ ...map, [field.key]: visible }));
          },
          error: error => {
            console.error(`Could not load ${field.ref} options:`, error);
            this.error.set(`Could not load options for ${field.label}.`);
          }
        });
      }
    }

    // 3. Edit mode: load the record and fill the form
    if (id) {
      this.loading.set(true);
      this.crud.get(config.key, id).subscribe({
        next: (record: EntityRecord) => {
          this.form.patchValue(record);
          this.loading.set(false);
        },
        error: () => {
          this.error.set('Could not load the record.');
          this.loading.set(false);
        }
      });
    }
  }

  private emptyValue(field: FieldConfig): string | boolean | null | string[] {
    switch (field.type) {
      case 'checkbox':
        return false;
      case 'multiref':
        return [];
      case 'select':
      case 'ref':
      case 'number':
        return null;
      default:
        return '';
    }
  }

  isChecked(key: string, value: string): boolean {
    const current: unknown = this.form.get(key)?.value;
    return Array.isArray(current) && current.includes(value);
  }

  toggle(key: string, value: string, event: Event) {
    const control = this.form.get(key)!;
    const current: unknown = control.value;
    const values = Array.isArray(current) ? current.filter((item): item is string => typeof item === 'string') : [];
    const target = event.target;
    if (!(target instanceof HTMLInputElement)) return;
    control.setValue(target.checked ? [...values, value] : values.filter(item => item !== value));
  }

  errorText(field: FieldConfig): string | null {
    const control = this.form.get(field.key);
    if (!control || !control.touched || control.valid) return null;
    if (control.hasError('required')) return 'This field is required.';
    if (control.hasError('min')) return `Must be at least ${field.min}.`;
    if (control.hasError('selfParent')) return 'An org unit cannot be its own parent.';
    return 'Invalid value.';
  }

  save() {
    const config = this.config();
    if (!config) return;

    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    // Empty optional inputs are sent as null instead of ''
    const body: Record<string, unknown> = {};
    for (const field of config.fields) {
      const value = this.form.value[field.key];
      body[field.key] = value === '' ? null : value;
    }

    this.saving.set(true);
    const id = this.recordId();
    const request = id ? this.crud.update(config.key, id, body) : this.crud.create(config.key, body);

    request.subscribe({
      next: () => this.router.navigate(['/', config.key]),
      error: () => {
        this.error.set('Saving failed. Please try again.');
        this.saving.set(false);
      }
    });
  }
}