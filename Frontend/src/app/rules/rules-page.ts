import { HttpErrorResponse } from '@angular/common/http';
import {
  afterNextRender,
  Component,
  ElementRef,
  Injector,
  OnInit,
  ViewChild,
  inject,
  signal
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import type { ValidatorFn } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { RosterService } from '../roster/roster.service';
import type { HorizonSummary } from '../roster/roster.service';
import { CrudService } from '../crud/crud.service';
import type { Option } from '../crud/entity-config';
import { RuleCatalogService } from './rule-catalog.service';
import type {
  CreateRule,
  ParseRuleResponse,
  Rule,
  RuleParameterProperty,
  RuleType
} from './rule-catalog.service';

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
  private readonly rosterService = inject(RosterService);
  private readonly route = inject(ActivatedRoute);
  private readonly injector = inject(Injector);
  private readonly loadedPickerSources = new Set<string>();

  @ViewChild('ruleDialog') private ruleDialog?: ElementRef<HTMLDialogElement>;

  readonly types = signal<RuleType[]>([]);
  readonly rules = signal<Rule[]>([]);
  readonly orgUnits = signal<Option[]>([]);
  readonly pickerOptions = signal<Record<string, Option[]>>({});
  readonly horizons = signal<HorizonSummary[]>([]);
  readonly selectedType = signal<RuleType | null>(null);
  readonly editingRule = signal<Rule | null>(null);
  readonly fieldErrors = signal<Record<string, string>>({});
  readonly parameterInputErrors = signal<Record<string, string>>({});
  readonly error = signal<string | null>(null);
  readonly optionError = signal<string | null>(null);
  readonly comparisonMessage = signal<string | null>(null);
  readonly comparisonHorizonId = signal('');
  readonly presetA = signal(0.5);
  readonly presetB = signal(1.5);
  readonly naturalText = signal('');
  readonly proposedDescription = signal<string | null>(null);
  readonly clarificationQuestion = signal<string | null>(null);
  readonly parseError = signal<string | null>(null);
  readonly activeView = signal<'rules' | 'weights'>('rules');
  readonly loading = signal(true);
  readonly parsing = signal(false);
  readonly saving = signal(false);
  readonly savingWeightId = signal<string | null>(null);
  readonly targetRuleId = signal<string | null>(null);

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
    const queryRuleId = this.route.snapshot.queryParamMap.get('ruleId');
    const queryDepartmentId = this.route.snapshot.queryParamMap.get('departmentId');
    this.targetRuleId.set(queryRuleId);

    this.loadPickerOptions('employees');
    this.rosterService.listHorizons().subscribe({
      next: horizons => {
        this.horizons.set(horizons);
        this.comparisonHorizonId.set(horizons[0]?.id ?? '');
      },
      error: () => this.comparisonMessage.set('Could not load horizons for comparison.')
    });

    this.crud.options('org-units').subscribe({
      next: units => {
        this.orgUnits.set(units);
        const departmentId = queryDepartmentId && units.some(unit => unit.value === queryDepartmentId)
          ? queryDepartmentId
          : units[0]?.value;
        if (departmentId) {
          this.form.controls.departmentId.setValue(departmentId);
          this.loadRules(departmentId);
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

  selectType(keyOrCode: string): void {
    const type = this.findType(keyOrCode);
    this.selectedType.set(type);
    if (!type) {
      this.form.controls.typeCode.setValue(keyOrCode);
      return;
    }

    this.form.controls.typeCode.setValue(type.key);
    this.form.controls.isHard.setValue(type.defaultIsHard);
    this.form.controls.weight.setValue(type.defaultIsHard ? 0 : 1);
    if (type.configurable) this.form.controls.isHard.enable();
    else this.form.controls.isHard.disable();

    const controls: Record<string, FormControl> = {};
    for (const [name, property] of Object.entries(type.paramsSchema.properties ?? {})) {
      const validators: ValidatorFn[] = [];
      if (type.paramsSchema.required?.includes(name)) validators.push(Validators.required);
      if (property.minimum !== undefined) validators.push(Validators.min(property.minimum));
      if (property.maximum !== undefined) validators.push(Validators.max(property.maximum));
      controls[name] = new FormControl(this.defaultValue(property), {
        nonNullable: true,
        validators
      });
      const source = this.pickerSource(property);
      if (source) this.loadPickerOptions(source);
    }
    this.form.setControl('parameters', new FormGroup(controls));
    this.fieldErrors.set({});
    this.parameterInputErrors.set({});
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
    this.updateScopeTargetValidators(scope);
  }

  setSeverity(value: string): void {
    this.form.controls.isHard.setValue(value === 'hard');
  }

  openCreateDialog(typeKey = this.types()[0]?.key ?? ''): void {
    if (!this.form.controls.departmentId.value || !typeKey) return;
    this.editingRule.set(null);
    this.fieldErrors.set({});
    this.error.set(null);
    this.changeScope('Global');
    this.selectType(typeKey);
    this.showRuleDialog();
  }

  openEditDialog(rule: Rule): void {
    const type = this.findType(rule.typeCode);
    if (!type) {
      this.error.set(`Rule type "${rule.typeCode}" is not present in the current catalog.`);
      return;
    }

    let parameters: Record<string, unknown>;
    try {
      parameters = JSON.parse(rule.parametersJson) as Record<string, unknown>;
    } catch {
      this.error.set('The saved rule parameters could not be read.');
      return;
    }

    this.editingRule.set(rule);
    this.error.set(null);
    this.fieldErrors.set({});
    this.selectType(type.key);
    this.form.patchValue({
      departmentId: rule.departmentId,
      scope: this.canonicalScope(rule.scope),
      scopeRefId: rule.scopeRefId,
      isHard: rule.isHard,
      weight: rule.weight
    });
    this.updateScopeTargetValidators(rule.scope);
    this.form.controls.parameters.patchValue(parameters);
    this.showRuleDialog();
  }

  closeDialog(): void {
    this.ruleDialog?.nativeElement.close();
    this.editingRule.set(null);
    this.fieldErrors.set({});
  }

  onDialogClosed(): void {
    this.editingRule.set(null);
    this.fieldErrors.set({});
  }

  save(): void {
    if (this.form.invalid || !this.selectedType()) {
      this.form.markAllAsTouched();
      return;
    }

    const payload = this.toCreateRule();
    this.saving.set(true);
    this.error.set(null);

    const editing = this.editingRule();
    if (editing) {
      this.catalog.updateRule(editing.id, payload).subscribe({
        next: () => {
          this.rules.update(current => current.map(item => item.id === editing.id
            ? { ...item, ...payload }
            : item));
          this.finishSave();
        },
        error: response => this.handleSaveError(response)
      });
      return;
    }

    this.catalog.createRule(payload).subscribe({
      next: created => {
        this.rules.update(current => [...current, created]);
        this.finishSave();
      },
      error: response => this.handleSaveError(response)
    });
  }

  toggle(rule: Rule): void {
    this.catalog.toggleRule(rule.id, !rule.isActive).subscribe({
      next: () => this.rules.update(current => current.map(item =>
        item.id === rule.id ? { ...item, isActive: !item.isActive } : item)),
      error: () => this.error.set('Could not update the rule status.')
    });
  }

  updateWeight(rule: Rule, rawWeight: string): void {
    const weight = Number(rawWeight);
    if (!Number.isFinite(weight) || weight < 0) return;

    const normalizedWeight = Math.trunc(weight);
    this.savingWeightId.set(rule.id);
    this.catalog.updateRule(rule.id, {
      departmentId: rule.departmentId,
      typeCode: rule.typeCode,
      scope: rule.scope,
      scopeRefId: rule.scopeRefId,
      isHard: false,
      weight: normalizedWeight,
      parametersJson: rule.parametersJson
    }).subscribe({
      next: () => {
        this.rules.update(current => current.map(item => item.id === rule.id
          ? { ...item, weight: normalizedWeight }
          : item));
        this.savingWeightId.set(null);
      },
      error: response => {
        this.savingWeightId.set(null);
        this.error.set(this.errorMessage(response, 'Could not update the soft-rule weight.'));
      }
    });
  }

  parseNaturalLanguage(): void {
    const text = this.naturalText().trim();
    const departmentId = this.form.controls.departmentId.value;
    this.parseError.set(null);
    this.clarificationQuestion.set(null);
    this.proposedDescription.set(null);
    if (!departmentId || !text) {
      this.parseError.set('Select an organizational unit and enter a rule description.');
      return;
    }

    this.parsing.set(true);
    this.catalog.parseRule(departmentId, text).subscribe({
      next: response => {
        this.parsing.set(false);
        this.applyParseResponse(response);
      },
      error: response => {
        this.parsing.set(false);
        this.parseError.set(this.errorMessage(response, 'Could not interpret the rule. The graphical editor is still available.'));
      }
    });
  }

  parameterFields(): Array<[string, RuleParameterProperty]> {
    return Object.entries(this.selectedType()?.paramsSchema.properties ?? {});
  }

  findType(keyOrCode: string): RuleType | null {
    return this.lookupType(keyOrCode);
  }

  enumValues(property: RuleParameterProperty): Array<string | number | boolean> | null {
    return property.enum ?? property.items?.enum ?? null;
  }

  pickerSource(property: RuleParameterProperty): string | null {
    const hint = (property['x-picker'] ?? property.items?.['x-picker'] ?? '').toLowerCase();
    switch (hint) {
      case 'employee':
      case 'employees':
        return 'employees';
      case 'skill':
      case 'skills':
      case 'competency':
      case 'competencies':
        return 'competencies';
      case 'shift':
      case 'shifts':
      case 'shift-type':
      case 'shift-types':
        return 'shift-types';
      case 'org-unit':
      case 'org-units':
        return 'org-units';
      default:
        return null;
    }
  }

  optionsFor(property: RuleParameterProperty): Option[] {
    const source = this.pickerSource(property);
    if (!source) return [];
    return source === 'org-units' ? this.orgUnits() : this.pickerOptions()[source] ?? [];
  }

  isRequiredParameter(name: string): boolean {
    return this.selectedType()?.paramsSchema.required?.includes(name) ?? false;
  }

  descriptionPreview(): string {
    const type = this.selectedType();
    return type ? this.renderDescription(type, this.form.controls.parameters.getRawValue()) : '';
  }

  descriptionForRule(rule: Rule): string {
    const type = this.lookupType(rule.typeCode);
    if (!type) return `Unknown rule type: ${rule.typeCode}`;
    try {
      return this.renderDescription(type, JSON.parse(rule.parametersJson) as Record<string, unknown>);
    } catch {
      return type.description;
    }
  }

  scopeLabel(scope: string): string {
    switch (this.canonicalScope(scope)) {
      case 'Global': return 'Global';
      case 'OrgUnit': return 'Organizational unit';
      case 'EmployeeGroup': return 'Employee group';
      case 'Employee': return 'Employee';
      default: return scope;
    }
  }

  scopeTargetLabel(rule: Rule): string {
    if (!rule.scopeRefId) return '—';
    const scope = this.canonicalScope(rule.scope);
    const options = scope === 'OrgUnit'
      ? this.orgUnits()
      : scope === 'Employee'
        ? this.pickerOptions()['employees'] ?? []
        : [];
    return options.find(option => option.value === rule.scopeRefId)?.label ?? rule.scopeRefId;
  }

  scopeTargetOptions(): Option[] {
    switch (this.form.controls.scope.value) {
      case 'OrgUnit': return this.orgUnits();
      case 'Employee': return this.pickerOptions()['employees'] ?? [];
      default: return [];
    }
  }

  arrayInputValue(name: string): string {
    const value: unknown = this.form.controls.parameters.get(name)?.value;
    return Array.isArray(value) ? value.join(', ') : '';
  }

  setArrayInputValue(name: string, value: string): void {
    const property = this.selectedType()?.paramsSchema.properties[name];
    const values: unknown[] = value.split(',').map(item => item.trim()).filter(Boolean);
    this.form.controls.parameters.get(name)?.setValue(values.map(item =>
      property?.items?.type === 'integer' ? Number.parseInt(String(item), 10)
        : property?.items?.type === 'number' ? Number(item)
          : item));
  }

  jsonInputValue(name: string): string {
    const value: unknown = this.form.controls.parameters.get(name)?.value;
    return JSON.stringify(value ?? {});
  }

  setJsonInputValue(name: string, value: string): void {
    try {
      const parsed: unknown = JSON.parse(value);
      if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
        throw new Error('Expected a JSON object.');
      }
      this.form.controls.parameters.get(name)?.setValue(parsed as Record<string, unknown>);
      this.parameterInputErrors.update(current => {
        const next = { ...current };
        delete next[name];
        return next;
      });
    } catch {
      const control = this.form.controls.parameters.get(name);
      control?.setErrors({ ...control.errors, invalidJson: true });
      this.parameterInputErrors.update(current => ({ ...current, [name]: 'Enter valid JSON.' }));
    }
  }

  schemaInputType(property: RuleParameterProperty): string {
    if (property.format === 'date' || property.format === 'time') return property.format;
    return property.type === 'integer' || property.type === 'number' ? 'number' : 'text';
  }

  setPresetMultiplier(preset: 'a' | 'b', rawValue: string): void {
    const value = Number(rawValue);
    if (preset === 'a') this.presetA.set(value);
    else this.presetB.set(value);
  }

  fieldError(name: string): string | null {
    const key = Object.keys(this.fieldErrors()).find(item =>
      item.toLowerCase() === name.toLowerCase());
    return key ? this.fieldErrors()[key] : null;
  }

  runWeightComparison(): void {
    const horizonId = this.comparisonHorizonId();
    if (!horizonId) {
      this.comparisonMessage.set('Select a horizon before comparing presets.');
      return;
    }
    if (!Number.isFinite(this.presetA()) || !Number.isFinite(this.presetB()) ||
        this.presetA() < 0 || this.presetB() < 0) {
      this.comparisonMessage.set('Preset multipliers must be non-negative numbers.');
      return;
    }

    const horizon = this.horizons().find(item => item.id === horizonId);
    this.comparisonMessage.set(
      `Comparison is not available in the backend yet. No runs were started for ${horizon?.start ?? 'the selected horizon'}–${horizon?.end ?? ''}.`
    );
  }

  private toCreateRule(): CreateRule {
    const values = this.form.getRawValue();
    return {
      departmentId: values.departmentId,
      typeCode: values.typeCode,
      scope: values.scope,
      scopeRefId: values.scope === 'Global' ? null : values.scopeRefId,
      isHard: values.isHard,
      weight: values.isHard ? 0 : Math.trunc(values.weight),
      parametersJson: JSON.stringify(values.parameters)
    };
  }

  private finishSave(): void {
    this.saving.set(false);
    this.closeDialog();
  }

  private showRuleDialog(): void {
    const dialog = this.ruleDialog?.nativeElement;
    if (dialog && !dialog.open && typeof dialog.showModal === 'function') {
      dialog.showModal();
    }
  }

  private handleSaveError(response: unknown): void {
    this.saving.set(false);
    this.applyServerErrors(response);
  }

  private applyServerErrors(response: unknown): void {
    if (response instanceof HttpErrorResponse) {
      const payload = response.error as {
        errors?: Array<{ field?: string; message?: string }>;
        message?: string;
      } | null;
      if (payload?.errors?.length) {
        const errors = Object.fromEntries(payload.errors
          .filter(item => item.field && item.message)
          .map(item => [item.field!, item.message!]));
        this.fieldErrors.set(errors);
        this.error.set('Please correct the highlighted fields.');
        return;
      }
    }
    this.error.set(this.errorMessage(response, 'Could not save the rule.'));
  }

  private errorMessage(response: unknown, fallback: string): string {
    if (response instanceof HttpErrorResponse) {
      const payload = response.error as { message?: unknown; error?: unknown } | null;
      if (typeof payload?.message === 'string') return payload.message;
      if (typeof payload?.error === 'string') return payload.error;
    }
    return fallback;
  }

  private applyParseResponse(response: ParseRuleResponse): void {
    this.proposedDescription.set(response.humanReadableDescription);
    if (response.needsClarification) {
      this.clarificationQuestion.set(response.clarificationQuestion ?? 'Please clarify the rule.');
      return;
    }

    const draft = response.extractedRule;
    if (!draft) {
      this.parseError.set('The parser did not return a structured rule.');
      return;
    }

    const type = this.lookupType(draft.typeCode);
    if (!type) {
      this.parseError.set(`The proposed type "${draft.typeCode}" is not in the catalog. Choose a catalog type to continue.`);
      return;
    }

    let parameters: Record<string, unknown>;
    try {
      parameters = JSON.parse(draft.parametersJson) as Record<string, unknown>;
    } catch {
      this.parseError.set('The proposed parameters could not be read.');
      return;
    }

    const scope = this.canonicalScope(draft.scope);
    this.openCreateDialog(type.key);
    this.changeScope(scope);
    this.form.patchValue({
      scope,
      scopeRefId: scope === 'OrgUnit'
        ? draft.scopeRefId ?? this.form.controls.departmentId.value
        : draft.scopeRefId,
      isHard: draft.isHard,
      weight: draft.weight
    });
    this.form.controls.parameters.patchValue(parameters);
  }

  private lookupType(keyOrCode: string): RuleType | null {
    const normalized = keyOrCode.toLowerCase();
    return this.types().find(type =>
      type.key.toLowerCase() === normalized || type.code.toLowerCase() === normalized) ?? null;
  }

  private updateScopeTargetValidators(scope: string): void {
    const target = this.form.controls.scopeRefId;
    if (this.canonicalScope(scope) === 'Global') target.clearValidators();
    else target.setValidators(Validators.required);
    target.updateValueAndValidity({ emitEvent: false });
  }

  private canonicalScope(scope: string): string {
    const normalized = scope.replace(/[^a-z]/gi, '').toLowerCase();
    switch (normalized) {
      case 'global': return 'Global';
      case 'orgunit':
      case 'department': return 'OrgUnit';
      case 'employeegroup': return 'EmployeeGroup';
      case 'employee': return 'Employee';
      default: return scope;
    }
  }

  private renderDescription(type: RuleType, parameters: Record<string, unknown>): string {
    return type.description.replace(/\{(\w+)\}/g, (template, name: string) => {
      const value = parameters[name];
      if (value === null || value === undefined || value === '') return template;
      const property = type.paramsSchema.properties[name];
      const source = property ? this.pickerSource(property) : null;
      const options = source === 'org-units'
        ? this.orgUnits()
        : source
          ? this.pickerOptions()[source] ?? []
          : [];
      const label = (item: unknown) => {
        const option = options.find(candidate => candidate.value === String(item));
        return option?.label ?? String(item);
      };
      return Array.isArray(value) ? value.map(label).join(', ') : label(value);
    });
  }

  private loadRules(departmentId: string): void {
    this.catalog.getRules(departmentId).subscribe({
      next: rules => {
        this.rules.set(rules);
        this.focusTargetRule();
      },
      error: () => this.error.set('Could not load rules for this organizational unit.')
    });
  }

  private focusTargetRule(): void {
    const ruleId = this.targetRuleId();
    if (!ruleId) return;

    afterNextRender(() => {
      document.getElementById(`rule-${ruleId}`)?.scrollIntoView({
        behavior: 'smooth',
        block: 'center'
      });
    }, { injector: this.injector });
  }

  private loadPickerOptions(source: string): void {
    if (source === 'org-units' || this.loadedPickerSources.has(source)) return;
    this.loadedPickerSources.add(source);
    this.crud.options(source).subscribe({
      next: options => this.pickerOptions.update(current => ({ ...current, [source]: options })),
      error: () => {
        this.loadedPickerSources.delete(source);
        this.optionError.set(`Could not load ${source.replace('-', ' ')} options.`);
      }
    });
  }

  private defaultValue(property: RuleParameterProperty): unknown {
    if (property.default !== undefined) return property.default;
    const enumValues = this.enumValues(property);
    if (enumValues?.length) return property.type === 'array' ? [] : enumValues[0];
    if (property.type === 'array') return [];
    if (property.type === 'object') return {};
    if (property.type === 'boolean') return false;
    if (property.type === 'integer' || property.type === 'number') return property.minimum ?? null;
    return '';
  }
}
