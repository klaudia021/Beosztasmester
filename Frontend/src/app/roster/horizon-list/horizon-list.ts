import { HttpErrorResponse } from '@angular/common/http';
import { Component, computed, ElementRef, inject, signal, ViewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Subject, catchError, finalize, startWith, switchMap } from 'rxjs';
import { RuleCatalogService } from '../../rules/rule-catalog.service';
import type { Rule, RuleType } from '../../rules/rule-catalog.service';
import { JobTrigger } from '../job-trigger/job-trigger';
import { RosterService } from '../roster.service';
import type { HorizonDemand, HorizonFilters, HorizonSummary } from '../roster.service';

type HorizonStatusFilter = HorizonSummary['status'] | 'ALL';

@Component({
  selector: 'app-horizon-list',
  standalone: true,
  imports: [JobTrigger],
  templateUrl: './horizon-list.html',
  styleUrl: './horizon-list.css'
})
export class HorizonList {
  private readonly rosterService = inject(RosterService);
  private readonly catalog = inject(RuleCatalogService);
  private readonly filterChanges = new Subject<HorizonFilters | null>();

  readonly horizons = signal<HorizonSummary[]>([]);
  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly expandedHorizonId = signal<string | null>(null);
  readonly rulesByHorizonId = signal<Record<string, Rule[]>>({});
  readonly rulesLoadingId = signal<string | null>(null);
  readonly rulesError = signal<string | null>(null);
  readonly demandsByHorizonId = signal<Record<string, HorizonDemand[]>>({});
  readonly demandsLoadingId = signal<string | null>(null);
  readonly demandsError = signal<string | null>(null);
  readonly ruleTypes = signal<RuleType[]>([]);
  readonly status = this.rosterService.status;
  readonly runBusy = this.rosterService.isBusy;
  readonly pendingDelete = signal<HorizonSummary | null>(null);
  readonly deleting = signal(false);
  readonly deleteError = signal<string | null>(null);
  readonly startDateFilter = signal('');
  readonly endDateFilter = signal('');
  readonly statusFilter = signal<HorizonStatusFilter>('ALL');
  readonly horizonStatuses: HorizonSummary['status'][] = [
    'DRAFT',
    'ACTIVE',
    'PUBLISHED',
    'CLOSED',
    'ARCHIVED'
  ];
  readonly hasActiveFilters = computed(() =>
    Boolean(this.startDateFilter() || this.endDateFilter()) || this.statusFilter() !== 'ALL'
  );
  readonly hasInvalidDateRange = computed(() =>
    Boolean(this.startDateFilter() && this.endDateFilter() &&
      this.startDateFilter() > this.endDateFilter())
  );
  @ViewChild('deleteDialog') private deleteDialog?: ElementRef<HTMLDialogElement>;

  constructor() {
    this.catalog.getTypes().subscribe({
      next: types => this.ruleTypes.set(types),
      error: () => this.ruleTypes.set([])
    });

    this.filterChanges.pipe(
      startWith(this.currentFilters()),
      switchMap(filters => {
        if (filters === null) {
          this.loading.set(false);
          return EMPTY;
        }

        this.loading.set(true);
        this.error.set(null);
        return this.rosterService.listHorizons(filters).pipe(
          catchError(error => {
            console.error('Could not load horizons:', error);
            this.error.set('Could not load horizons. Is the backend running?');
            return EMPTY;
          }),
          finalize(() => this.loading.set(false))
        );
      }),
      takeUntilDestroyed()
    ).subscribe(horizons => {
      this.horizons.set(horizons);
      const expanded = this.expandedHorizonId();
      if (expanded && !horizons.some(horizon => horizon.id === expanded)) {
        this.expandedHorizonId.set(null);
      }
    });

    this.rosterService.horizonListRefresh$
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.refreshHorizons());
  }

  durationLabel(horizon: HorizonSummary): string {
    const start = Date.parse(`${horizon.start}T00:00:00Z`);
    const end = Date.parse(`${horizon.end}T00:00:00Z`);
    if (!Number.isFinite(start) || !Number.isFinite(end) || end < start) return 'Invalid date range';

    const days = Math.floor((end - start) / 86_400_000) + 1;
    const dayLabel = days === 1 ? 'day' : 'days';
    if (days % 7 !== 0) return `${days} ${dayLabel}`;

    const weeks = days / 7;
    return `${days} ${dayLabel} (${weeks} ${weeks === 1 ? 'week' : 'weeks'})`;
  }

  toggleHorizon(horizon: HorizonSummary): void {
    if (this.expandedHorizonId() === horizon.id) {
      this.expandedHorizonId.set(null);
      return;
    }

    this.expandedHorizonId.set(horizon.id);
    this.rulesError.set(null);
    this.rulesLoadingId.set(horizon.id);
    const horizonId = horizon.id;
    this.catalog.getRules(horizon.departmentId, true).subscribe({
      next: rules => {
        const sorted = [...rules].sort((left, right) =>
          Number(right.isHard) - Number(left.isHard) ||
          left.typeCode.localeCompare(right.typeCode));
        this.rulesByHorizonId.update(map => ({ ...map, [horizonId]: sorted }));
        if (this.rulesLoadingId() === horizonId) this.rulesLoadingId.set(null);
      },
      error: () => {
        if (this.rulesLoadingId() === horizonId) {
          this.rulesError.set('Could not load the active rules for this horizon.');
          this.rulesLoadingId.set(null);
        }
      }
    });

    this.demandsError.set(null);
    this.demandsLoadingId.set(horizon.id);
    this.rosterService.listDemands(horizon.departmentId, horizon.start, horizon.end).subscribe({
      next: demands => {
        const sorted = [...demands].sort((left, right) => left.date.localeCompare(right.date));
        this.demandsByHorizonId.update(map => ({ ...map, [horizonId]: sorted }));
        if (this.demandsLoadingId() === horizonId) this.demandsLoadingId.set(null);
      },
      error: () => {
        if (this.demandsLoadingId() === horizonId) {
          this.demandsError.set('Could not load the coverage requirements for this horizon.');
          this.demandsLoadingId.set(null);
        }
      }
    });
  }

  demandsFor(horizon: HorizonSummary): HorizonDemand[] {
    return this.demandsByHorizonId()[horizon.id] ?? [];
  }

  competencyLabel(demand: HorizonDemand): string {
    if (demand.requiredSkillCode) {
      return demand.requiredSkillName
        ? `${demand.requiredSkillCode} · ${demand.requiredSkillName}`
        : demand.requiredSkillCode;
    }
    return demand.requiredSkillName ?? 'Any (no specific competency)';
  }

  activeRulesFor(horizon: HorizonSummary): Rule[] {
    return this.rulesByHorizonId()[horizon.id] ?? [];
  }

  findRuleType(typeCode: string): RuleType | null {
    const normalized = typeCode.toLowerCase();
    const direct = this.ruleTypes().find(type =>
      type.key.toLowerCase() === normalized || type.code.toLowerCase() === normalized);
    if (direct) return direct;

    const legacy = normalized.replace(/_\d+$/, '');
    return this.ruleTypes().find(type =>
      type.key.toLowerCase() === legacy || type.code.toLowerCase() === legacy) ?? null;
  }

  ruleTypeLabel(rule: Rule): string {
    const type = this.findRuleType(rule.typeCode);
    return type ? `${type.code} · ${type.name}` : rule.typeCode;
  }

  describeRule(rule: Rule): string {
    const type = this.findRuleType(rule.typeCode);
    if (!type) return `Unknown rule type: ${rule.typeCode}`;

    let parameters: Record<string, unknown>;
    try {
      parameters = JSON.parse(rule.parametersJson) as Record<string, unknown>;
    } catch {
      return type.description;
    }

    return type.description.replace(/\{(\w+)\}/g, (template, name: string) => {
      const value = parameters[name];
      if (value === null || value === undefined || value === '') return template;
      return Array.isArray(value) ? value.join(', ') : String(value);
    });
  }

  scopeLabel(rule: Rule): string {
    const normalized = rule.scope.replace(/[^a-z]/gi, '').toLowerCase();
    switch (normalized) {
      case 'global':
        return 'Global';
      case 'orgunit':
      case 'department':
        return 'Organizational unit';
      case 'employeegroup':
        return 'Employee group';
      case 'employee':
        return 'Employee';
      default:
        return rule.scope;
    }
  }

  updateDateFilter(bound: 'start' | 'end', event: Event): void {
    const value = (event.currentTarget as HTMLInputElement).value;
    if (bound === 'start') {
      this.startDateFilter.set(value);
    } else {
      this.endDateFilter.set(value);
    }
    this.refreshHorizons();
  }

  updateStatusFilter(event: Event): void {
    const value = (event.currentTarget as HTMLSelectElement).value;
    this.statusFilter.set(
      this.horizonStatuses.find(status => status === value) ?? 'ALL'
    );
    this.refreshHorizons();
  }

  clearFilters(): void {
    this.startDateFilter.set('');
    this.endDateFilter.set('');
    this.statusFilter.set('ALL');
    this.refreshHorizons();
  }

  private refreshHorizons(): void {
    this.filterChanges.next(this.hasInvalidDateRange() ? null : this.currentFilters());
  }

  private currentFilters(): HorizonFilters {
    const filters: HorizonFilters = {};
    if (this.startDateFilter()) filters.startDate = this.startDateFilter();
    if (this.endDateFilter()) filters.endDate = this.endDateFilter();
    const status = this.statusFilter();
    if (status !== 'ALL') filters.status = status;
    return filters;
  }

  canGenerate(horizon: HorizonSummary): boolean {
    return horizon.status !== 'CLOSED' &&
      horizon.status !== 'ARCHIVED' &&
      !horizon.hasActiveSolverRun;
  }

  viewRosters(horizon: HorizonSummary): void {
    this.rosterService.showHorizonVersions(horizon.id);
  }

  openDeleteDialog(horizon: HorizonSummary): void {
    this.pendingDelete.set(horizon);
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
    const horizon = this.pendingDelete();
    if (!horizon || this.deleting()) return;

    this.deleting.set(true);
    this.rosterService.deleteHorizon(horizon.id).subscribe({
      next: () => {
        this.horizons.update(horizons => horizons.filter(item => item.id !== horizon.id));
        this.deleteDialog?.nativeElement.close();
      },
      error: (error: HttpErrorResponse) => {
        console.error('Could not delete horizon:', error);
        this.deleteError.set('Could not delete the horizon. Please try again.');
        this.deleting.set(false);
      }
    });
  }
}
