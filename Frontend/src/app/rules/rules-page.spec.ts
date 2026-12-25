import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { vi } from 'vitest';
import { CrudService } from '../crud/crud.service';
import { RosterService } from '../roster/roster.service';
import { RuleCatalogService } from './rule-catalog.service';
import type { RuleType } from './rule-catalog.service';
import { RulesPage } from './rules-page';

describe('RulesPage', () => {
  const type = (
    code: string,
    key: string,
    properties: RuleType['paramsSchema']['properties'],
    required: string[] = [],
    description = 'Rule'
  ): RuleType => ({
    code,
    key,
    name: key,
    paramsSchema: { type: 'object', properties, required },
    defaultSeverity: 'HARD',
    defaultIsHard: true,
    configurable: true,
    description,
    descriptionEn: description
  });

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [RulesPage],
      providers: [
        provideRouter([]),
        {
          provide: RuleCatalogService,
          useValue: {
            getTypes: vi.fn(() => of([])),
            getRules: vi.fn(() => of([])),
            createRule: vi.fn(() => of({})),
            updateRule: vi.fn(() => of(undefined)),
            toggleRule: vi.fn(() => of(undefined)),
            parseRule: vi.fn(() => of({}))
          }
        },
        { provide: CrudService, useValue: { options: vi.fn(() => of([])) } },
        { provide: RosterService, useValue: { listHorizons: vi.fn(() => of([])) } }
      ]
    }).compileComponents();
  });

  it('builds enum and numeric controls with schema defaults and constraints', () => {
    const fixture = TestBed.createComponent(RulesPage);
    const component = fixture.componentInstance;
    const ruleType = type('H6', 'MAX_HOURS', {
      period: { type: 'string', enum: ['week', 'month'], default: 'month' },
      maxHours: { type: 'number', minimum: 1, maximum: 80, default: 40 },
      minDaysOff: { type: 'integer', enum: [1, 2, 3], default: 2 }
    }, ['period', 'maxHours'], 'Maximum {maxHours} hours per {period}');
    component.types.set([ruleType]);
    component.selectType(ruleType.key);

    expect(component.form.controls.parameters.get('period')?.value).toBe('month');
    expect(component.form.controls.parameters.get('maxHours')?.value).toBe(40);
    expect(component.form.controls.parameters.get('minDaysOff')?.value).toBe(2);
    expect(component.isRequiredParameter('period')).toBe(true);
    component.form.controls.parameters.get('maxHours')?.setValue(81);
    expect(component.form.controls.parameters.get('maxHours')?.invalid).toBe(true);
    component.form.controls.parameters.get('maxHours')?.setValue(60);
    expect(component.descriptionPreview()).toBe('Maximum 60 hours per month');
    expect(component.form.controls.parameters.get('maxHours')?.valid).toBe(true);

    fixture.destroy();
  });

  it('builds boolean and multi-select controls from array schema metadata', () => {
    const fixture = TestBed.createComponent(RulesPage);
    const component = fixture.componentInstance;
    const ruleType = type('S1', 'REQUESTS', {
      enabled: { type: 'boolean', default: true },
      shifts: { type: 'array', items: { type: 'string', enum: ['D', 'A', 'N'] } }
    });
    component.types.set([ruleType]);
    component.selectType(ruleType.key);

    expect(component.form.controls.parameters.get('enabled')?.value).toBe(true);
    expect(component.form.controls.parameters.get('shifts')?.value).toEqual([]);
    expect(component.enumValues(ruleType.paramsSchema.properties['shifts'])).toEqual(['D', 'A', 'N']);

    fixture.destroy();
  });

  it('uses schema picker hints to select the corresponding master-data source', () => {
    const fixture = TestBed.createComponent(RulesPage);
    const component = fixture.componentInstance;
    const ruleType = type('H4', 'ELIGIBILITY', {
      employeeId: { type: 'string', 'x-picker': 'employee' },
      competencyId: { type: 'string', 'x-picker': 'skill' },
      shiftTypeId: { type: 'string', 'x-picker': 'shift-type' }
    });
    component.types.set([ruleType]);
    component.selectType(ruleType.key);

    expect(component.pickerSource(ruleType.paramsSchema.properties['employeeId'])).toBe('employees');
    expect(component.pickerSource(ruleType.paramsSchema.properties['competencyId'])).toBe('competencies');
    expect(component.pickerSource(ruleType.paramsSchema.properties['shiftTypeId'])).toBe('shift-types');

    fixture.destroy();
  });

  it('fills a structured proposal for review without creating a rule', () => {
    const fixture = TestBed.createComponent(RulesPage);
    const component = fixture.componentInstance;
    const catalog = TestBed.inject(RuleCatalogService);
    const ruleType = type('H3', 'MIN_REST_HOURS', {
      hours: { type: 'integer', minimum: 0, maximum: 48, default: 11 }
    }, ['hours'], 'At least {hours} hours between shifts');
    component.types.set([ruleType]);
    component.form.controls.departmentId.setValue('unit-id');
    component.naturalText.set('At least eleven hours between shifts');
    const createRule = vi.spyOn(catalog, 'createRule');
    vi.spyOn(catalog, 'parseRule').mockReturnValue(of({
      needsClarification: false,
      clarificationQuestion: null,
      humanReadableDescription: 'At least 11 hours between shifts',
      extractedRule: {
        departmentId: 'unit-id',
        typeCode: ruleType.key,
        scope: 'Global',
        scopeRefId: null,
        isHard: true,
        weight: 0,
        parametersJson: '{"hours":11}'
      }
    }));

    component.parseNaturalLanguage();

    expect(component.proposedDescription()).toBe('At least 11 hours between shifts');
    expect(component.form.controls.parameters.get('hours')?.value).toBe(11);
    expect(createRule).not.toHaveBeenCalled();

    fixture.destroy();
  });

  it('keeps the graphical editor available when parsing fails', () => {
    const fixture = TestBed.createComponent(RulesPage);
    const component = fixture.componentInstance;
    const catalog = TestBed.inject(RuleCatalogService);
    const ruleType = type('H3', 'MIN_REST_HOURS', {
      hours: { type: 'integer', minimum: 0 }
    });
    component.types.set([ruleType]);
    component.form.controls.departmentId.setValue('unit-id');
    component.naturalText.set('A rule that the parser cannot handle');
    vi.spyOn(catalog, 'parseRule').mockReturnValue(
      throwError(() => new HttpErrorResponse({ status: 404 }))
    );

    component.parseNaturalLanguage();
    component.selectType(ruleType.key);

    expect(component.parseError()).toContain('Could not interpret');
    expect(component.form.controls.parameters.get('hours')).toBeTruthy();

    fixture.destroy();
  });

  it('renders every catalog rule including S5 and S7', () => {
    const fixture = TestBed.createComponent(RulesPage);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    component.types.set([
      type('S5', 'PATTERN_STABILITY', {}),
      type('S7', 'PREVIOUS_PUBLISHED_DEVIATION', {})
    ]);
    component.rules.set([
      {
        id: 'r5',
        departmentId: 'unit-1',
        typeCode: 'PATTERN_STABILITY',
        scope: 'Global',
        scopeRefId: null,
        isHard: false,
        weight: 1,
        parametersJson: '{}',
        isActive: true
      },
      {
        id: 'r7',
        departmentId: 'unit-1',
        typeCode: 'PREVIOUS_PUBLISHED_DEVIATION',
        scope: 'Global',
        scopeRefId: null,
        isHard: false,
        weight: 1,
        parametersJson: '{}',
        isActive: false
      }
    ]);
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('All rules');
    expect(text).toContain('S5');
    expect(text).toContain('PATTERN_STABILITY');
    expect(text).toContain('S7');
    expect(text).toContain('PREVIOUS_PUBLISHED_DEVIATION');
    expect(text).toContain('Disabled');

    fixture.destroy();
  });

  it('shows server field errors on the matching parameter control', () => {
    const fixture = TestBed.createComponent(RulesPage);
    const component = fixture.componentInstance;
    const catalog = TestBed.inject(RuleCatalogService);
    const ruleType = type('H3', 'MIN_REST_HOURS', {
      hours: { type: 'integer', minimum: 0 }
    }, ['hours']);
    component.types.set([ruleType]);
    component.form.controls.departmentId.setValue('unit-id');
    component.selectType(ruleType.key);
    component.form.controls.parameters.get('hours')?.setValue(11);
    vi.spyOn(catalog, 'createRule').mockReturnValue(throwError(() =>
      new HttpErrorResponse({
        status: 400,
        error: { errors: [{ field: 'parameters.hours', message: 'Value is invalid.' }] }
      })
    ));

    component.save();

    expect(component.fieldError('parameters.hours')).toBe('Value is invalid.');

    fixture.destroy();
  });
});
