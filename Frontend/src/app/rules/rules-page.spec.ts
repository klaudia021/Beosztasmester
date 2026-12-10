import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { CrudService } from '../crud/crud.service';
import { RuleCatalogService } from './rule-catalog.service';
import type { RuleType } from './rule-catalog.service';
import { RulesPage } from './rules-page';

describe('RulesPage', () => {
  it('builds parameter controls from the selected catalog schema', async () => {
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
            toggleRule: vi.fn(() => of(undefined))
          }
        },
        { provide: CrudService, useValue: { options: vi.fn(() => of([])) } }
      ]
    }).compileComponents();

    const fixture = TestBed.createComponent(RulesPage);
    const component = fixture.componentInstance;
    const type: RuleType = {
      code: 'H6',
      key: 'MAX_HOURS',
      name: 'Maximum hours',
      paramsSchema: {
        type: 'object',
        properties: {
          period: { type: 'string', enum: ['week', 'month'] },
          maxHours: { type: 'number', minimum: 0 }
        },
        required: ['period']
      },
      defaultSeverity: 'HARD',
      defaultIsHard: true,
      configurable: false,
      description: 'Maximum hours',
      descriptionEn: 'Maximum hours'
    };
    component.types.set([type]);
    component.selectType(type.key);

    expect(component.parameterFields().map(([name]) => name)).toEqual(['period', 'maxHours']);
    expect(component.form.controls.parameters.get('period')).toBeTruthy();
    expect(component.form.controls.parameters.get('maxHours')).toBeTruthy();
    expect(component.isRequiredParameter('period')).toBe(true);

    fixture.destroy();
  });
});
