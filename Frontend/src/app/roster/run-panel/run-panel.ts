import { Component, computed, inject, signal } from '@angular/core';
import { RosterService } from '../roster.service';
import type { SolverId } from '../solver-run.service';

type TimeLimitOption = '30' | '120' | '300' | 'custom';

@Component({
  selector: 'app-run-panel',
  standalone: true,
  templateUrl: './run-panel.html',
  styleUrl: './run-panel.css'
})
export class RunPanel {
  readonly rosterService = inject(RosterService);
  readonly solverId = this.rosterService.solverId;
  readonly timeLimitOption = signal<TimeLimitOption>('120');
  readonly customTimeLimitSeconds = signal(600);
  readonly isBusy = this.rosterService.isBusy;

  readonly qualityLabel = computed(() => {
    const run = this.rosterService.latestRun();
    if (this.rosterService.status() === 'FAILED') return 'Failed';
    if (!run) return '—';
    if (run.status === 'FAILED') return 'Failed';
    if (run.status === 'INFEASIBLE') return 'Infeasible';
    if (run.quality === 'OPTIMAL') return 'Optimal';
    if (run.quality === 'FEASIBLE') {
      return run.gapPercent === null
        ? 'Feasible'
        : `Feasible (gap ${run.gapPercent.toFixed(1)}%)`;
    }
    return run.status === 'CANCELLED' ? 'No solution saved' : '—';
  });

  readonly chartPoints = computed(() => {
    const samples = this.rosterService.objectiveHistory();
    if (samples.length === 0) return '';
    if (samples.length === 1) return '0,50 320,50';

    const values = samples.map(sample => sample.objective);
    const min = Math.min(...values);
    const max = Math.max(...values);
    const range = max - min || 1;
    return samples.map((sample, index) => {
      const x = index / (samples.length - 1) * 320;
      const y = 90 - ((sample.objective - min) / range * 80);
      return `${x},${y}`;
    }).join(' ');
  });

  onSolverChange(event: Event): void {
    const value = (event.currentTarget as HTMLSelectElement).value as SolverId;
    this.rosterService.setSolverId(value);
  }

  onTimeLimitChange(event: Event): void {
    const value = (event.currentTarget as HTMLSelectElement).value as TimeLimitOption;
    this.timeLimitOption.set(value);
    if (value !== 'custom') {
      this.rosterService.setTimeLimitSeconds(Number(value));
    } else {
      this.rosterService.setTimeLimitSeconds(this.customTimeLimitSeconds());
    }
  }

  onCustomTimeLimitChange(event: Event): void {
    const value = Number((event.currentTarget as HTMLInputElement).value);
    this.customTimeLimitSeconds.set(value);
    this.rosterService.setTimeLimitSeconds(value);
  }

  formatElapsed(seconds: number | null | undefined): string {
    if (seconds === null || seconds === undefined || !Number.isFinite(seconds)) return '—';
    const total = Math.floor(seconds);
    return `${Math.floor(total / 60).toString().padStart(2, '0')}:${(total % 60).toString().padStart(2, '0')}`;
  }

  formatNumber(value: number | null | undefined): string {
    return value === null || value === undefined || !Number.isFinite(value)
      ? '—'
      : value.toLocaleString(undefined, { maximumFractionDigits: 2 });
  }

  cancel(): void {
    if (window.confirm('Cancel this solver run? Any available partial roster will be kept.')) {
      this.rosterService.cancelRun();
    }
  }

  retry(): void {
    this.rosterService.retryRun();
  }
}
