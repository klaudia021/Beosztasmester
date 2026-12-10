import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import type { ValidatorFn } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { CrudService } from '../crud/crud.service';
import type { Option } from '../crud/entity-config';
import { RuleCatalogService } from './rule-catalog.service';
import type { CreateRule, Rule, RuleParameterProperty, RuleType } from './rule-catalog.service';

@Component({
  selector: 'app-rules-page',
  standalone: true,
  imports: [ReactiveFormsModule, RouterLink],
  templateUrl: './rules-page.html',
  styleUrl: './rules-page.css'
})
export class RulesPage implements OnInit {
  private readonly catalog = inject(RuleCatalogService);
  private readonly crud = inject(CrudService);

  readonly types = signal<RuleType[]>([]);
  readonly rules = signal<Rule[]>([]);
  readonly orgUnits = signal<Option[]>([]);
  readonly selectedType = signal<RuleType | null>(null);
  readonly fieldErrors = signal<Record<string, string>>({});
  readonly error = signal<string | null>(null);
  readonly loading = signal(true);
  readonly saving = signal(false);

  readonly form = new FormGroup({
    departmentId: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    typeCode: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    scope: new FormControl('Global', { nonNullable: true, validators: [Validators.required] }),
    scopeRefId: new FormControl<string | null>(null),
    isHard: new FormControl(true, { nonNullable: true }),
    weight: new FormControl(1, { nonNullable: true, validators: [Validators.min(0)] }),
    parameters: new FormGroup<Record<string, FormControl>>({})
  });

  ngOnInit(): void {
    this.crud.options('org-units').subscribe({
      next: units => {
        this.orgUnits.set(units);
        if (units.length) {
          this.form.controls.departmentId.setValue(units[0].value);
          this.loadRules(units[0].value);
        }
      },
      error: () => this.error.set('Could not load organizational units.')
    });
    this.catalog.getTypes().subscribe({
      next: types => {
        this.types.set(types);
        this.loading.set(false);
        if (types.length) this.selectType(types[0].key);
      },
      error: () => {
        this.loading.set(false);
        this.error.set('Could not load the rule-type catalog.');
      }
    });
  }

  selectType(key: string): void {
    const type = this.types().find(item => item.key === key) ?? null;
    this.selectedType.set(type);
    this.form.controls.typeCode.setValue(key);
    this.form.controls.isHard.setValue(type?.defaultIsHard ?? false);
    this.form.controls.isHard.enable();
    if (type && !type.configurable) this.form.controls.isHard.disable();

    const controls: Record<string, FormControl> = {};
    for (const [name, property] of Object.entries(type?.paramsSchema.properties ?? {})) {
      const validators: ValidatorFn[] = [];
      if (type?.paramsSchema.required?.includes(name)) validators.push(Validators.required);
      if (property.minimum !== undefined) validators.push(Validators.min(property.minimum));
      if (property.maximum !== undefined) validators.push(Validators.max(property.maximum));
      controls[name] = new FormControl(this.defaultValue(property), {
        nonNullable: property.type !== 'string',
        validators
      });
    }
    this.form.setControl('parameters', new FormGroup(controls));
    this.fieldErrors.set({});
  }

  changeDepartment(id: string): void {
    this.form.controls.departmentId.setValue(id);
    if (this.form.controls.scope.value === 'OrgUnit') {
      this.form.controls.scopeRefId.setValue(id);
    }
    this.loadRules(id);
  }

  changeScope(scope: string): void {
    this.form.controls.scope.setValue(scope);
    this.form.controls.scopeRefId.setValue(scope === 'OrgUnit'
      ? this.form.controls.departmentId.value
      : null);
  }

  save(): void {
    if (this.form.invalid || !this.selectedType()) {
      this.form.markAllAsTouched();
      return;
    }

    const values = this.form.getRawValue();
    const rule: CreateRule = {
      departmentId: values.departmentId,
      typeCode: values.typeCode,
      scope: values.scope,
      scopeRefId: values.scope === 'Global' ? null : values.scopeRefId,
      isHard: values.isHard,
      weight: values.isHard ? 0 : values.weight,
      parametersJson: JSON.stringify(values.parameters)
    };

    this.saving.set(true);
    this.error.set(null);
    this.catalog.createRule(rule).subscribe({
      next: created => {
        this.rules.update(current => [...current, created]);
        this.saving.set(false);
        this.form.controls.scopeRefId.setValue(null);
        this.selectType(created.typeCode);
      },
      error: (response: unknown) => {
        this.saving.set(false);
        this.applyServerErrors(response);
      }
    });
  }

  toggle(rule: Rule): void {
    this.catalog.toggleRule(rule.id, !rule.isActive).subscribe({
      next: () => this.rules.update(rows => rows.map(item =>
        item.id === rule.id ? { ...item, isActive: !item.isActive } : item)),
      error: () => this.error.set('Could not update the rule status.')
    });
  }

  parameterFields(): Array<[string, RuleParameterProperty]> {
    return Object.entries(this.selectedType()?.paramsSchema.properties ?? {});
  }

  descriptionPreview(): string {
    const description = this.selectedType()?.description ?? '';
    return description.replace(/\{(\w+)\}/g, (template, name: string) => {
      const value = this.form.controls.parameters.get(name)?.value;
      return value === null || value === undefined || value === '' ? template : String(value);
    });
  }

  isRequiredParameter(name: string): boolean {
    return this.selectedType()?.paramsSchema.required?.includes(name) ?? false;
  }

  private loadRules(departmentId: string): void {
    this.catalog.getRules(departmentId).subscribe({
      next: rules => this.rules.set(rules),
      error: () => this.error.set('Could not load rules for this organizational unit.')
    });
  }

  private defaultValue(property: RuleParameterProperty): unknown {
    if (property.default !== undefined) return property.default;
    if (property.enum?.length) return property.enum[0];
    if (property.type === 'boolean') return false;
    if (property.type === 'integer' || property.type === 'number') return property.minimum ?? null;
    return '';
  }

  private applyServerErrors(response: unknown): void {
    if (response instanceof HttpErrorResponse) {
      const payload = response.error as { errors?: Array<{ field?: string; message?: string }> } | null;
      if (payload?.errors?.length) {
        const errors = Object.fromEntries(payload.errors
          .filter(item => item.field && item.message)
          .map(item => [item.field!, item.message!]));
        this.fieldErrors.set(errors);
        this.error.set('Please correct the highlighted fields.');
        return;
      }
    }
    this.error.set('Could not save the rule.');
  }
}
