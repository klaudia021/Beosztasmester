import { Component, inject, signal } from '@angular/core';
import { JobTrigger } from '../job-trigger/job-trigger';
import { RosterService } from '../roster.service';
import type { HorizonSummary } from '../roster.service';

@Component({
  selector: 'app-horizon-list',
  standalone: true,
  imports: [JobTrigger],
  templateUrl: './horizon-list.html'
})
export class HorizonList {
  private readonly rosterService = inject(RosterService);

  readonly horizons = signal<HorizonSummary[]>([]);
  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly status = this.rosterService.status;

  constructor() {
    this.rosterService.listHorizons().subscribe({
      next: horizons => {
        this.horizons.set(horizons);
        this.loading.set(false);
      },
      error: error => {
        console.error('Could not load horizons:', error);
        this.error.set('Could not load horizons. Is the backend running?');
        this.loading.set(false);
      }
    });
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

  statusLabel(status: HorizonSummary['status']): string {
    switch (status) {
      case 'DRAFT':
        return 'Draft';
      case 'OPEN':
        return 'Open';
      case 'PUBLISHED':
        return 'Published roster';
      case 'CLOSED':
        return 'Closed';
      case 'ARCHIVED':
        return 'Archived';
    }
  }

  canGenerate(horizon: HorizonSummary): boolean {
    return horizon.status !== 'CLOSED' &&
      horizon.status !== 'ARCHIVED' &&
      !horizon.hasActiveSolverRun;
  }
}
