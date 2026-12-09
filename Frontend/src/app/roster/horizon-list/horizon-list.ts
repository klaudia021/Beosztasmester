import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { EMPTY, Subject, catchError, finalize, startWith, switchMap } from 'rxjs';
import { JobTrigger } from '../job-trigger/job-trigger';
import { RosterService } from '../roster.service';
import type { HorizonFilters, HorizonSummary } from '../roster.service';

type HorizonStatusFilter = HorizonSummary['status'] | 'ALL';

@Component({
  selector: 'app-horizon-list',
  standalone: true,
  imports: [JobTrigger],
  templateUrl: './horizon-list.html'
})
export class HorizonList {
  private readonly rosterService = inject(RosterService);
  private readonly filterChanges = new Subject<HorizonFilters | null>();

  readonly horizons = signal<HorizonSummary[]>([]);
  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly status = this.rosterService.status;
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
  constructor() {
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
    ).subscribe(horizons => this.horizons.set(horizons));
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
}
