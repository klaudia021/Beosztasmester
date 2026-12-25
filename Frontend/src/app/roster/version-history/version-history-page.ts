import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RosterService } from '../roster.service';
import type { HorizonSummary } from '../roster.service';
import { RosterVersionService } from '../roster-version.service';
import type { RosterVersionSummary } from '../solver-run.service';
import { VersionAuditTimeline } from '../audit-timeline/audit-timeline';
import { VersionCompare } from '../version-compare/version-compare';
import { VersionHistory } from './version-history';
import type { CompareRequest } from './version-history';

@Component({
  selector: 'app-version-history-page',
  standalone: true,
  imports: [VersionHistory, VersionCompare, VersionAuditTimeline],
  templateUrl: './version-history-page.html',
  styleUrl: './version-history-page.css'
})
export class VersionHistoryPage {
  private readonly rosterService = inject(RosterService);
  private readonly versionService = inject(RosterVersionService);
  private readonly destroyRef = inject(DestroyRef);

  readonly horizons = signal<HorizonSummary[]>([]);
  readonly horizonsLoading = signal(true);
  readonly horizonsError = signal<string | null>(null);
  readonly selectedHorizonId = signal('');
  readonly versions = signal<RosterVersionSummary[]>([]);
  readonly versionsLoading = signal(false);
  readonly versionsError = signal<string | null>(null);
  readonly comparePair = signal<CompareRequest | null>(null);
  readonly auditVersionId = signal<string | null>(null);

  constructor() {
    this.horizonsLoading.set(true);
    this.rosterService
      .listHorizons()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: horizons => {
          this.horizons.set(horizons);
          this.horizonsLoading.set(false);
          const active = this.rosterService.activeHorizonId();
          const initial = horizons.find(horizon => horizon.id === active)?.id
            ?? horizons[0]?.id
            ?? '';
          if (initial) {
            this.selectHorizon(initial);
          }
        },
        error: (error: unknown) => {
          this.horizonsLoading.set(false);
          this.horizonsError.set(this.errorMessage(error, 'Could not load horizons.'));
        }
      });
  }

  selectHorizon(horizonId: string): void {
    this.selectedHorizonId.set(horizonId);
    this.comparePair.set(null);
    this.auditVersionId.set(null);
    this.reloadVersions();
  }

  onHorizonChange(event: Event): void {
    const horizonId = (event.currentTarget as HTMLSelectElement).value;
    if (horizonId) this.selectHorizon(horizonId);
  }

  reloadVersions(): void {
    const horizonId = this.selectedHorizonId();
    if (!horizonId) {
      this.versions.set([]);
      return;
    }

    this.versionsLoading.set(true);
    this.versionsError.set(null);
    this.versionService
      .listVersions(horizonId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: versions => {
          if (this.selectedHorizonId() !== horizonId) return;
          this.versions.set(versions);
          this.versionsLoading.set(false);
        },
        error: (error: unknown) => {
          if (this.selectedHorizonId() !== horizonId) return;
          this.versionsLoading.set(false);
          this.versionsError.set(
            this.errorMessage(error, 'Could not load the version history for this horizon.')
          );
        }
      });
  }

  onVersionsChanged(): void {
    this.reloadVersions();
  }

  onCompareRequested(request: CompareRequest): void {
    this.comparePair.set(request);
  }

  onAuditRequested(versionId: string): void {
    this.auditVersionId.set(versionId);
  }

  private errorMessage(error: unknown, fallback: string): string {
    if (error instanceof HttpErrorResponse) {
      const body = error.error as { error?: unknown } | null;
      if (typeof body?.error === 'string' && body.error.trim()) {
        return body.error;
      }
    }
    return fallback;
  }
}
