import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  Input,
  OnChanges,
  SimpleChanges,
  computed,
  inject,
  signal
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { forkJoin, map } from 'rxjs';
import type { Observable } from 'rxjs';
import { RosterVersionService } from '../roster-version.service';
import type { AuditEntry } from '../roster-version.service';
import type { RosterVersionSummary } from '../solver-run.service';

@Component({
  selector: 'app-version-audit-timeline',
  standalone: true,
  imports: [DatePipe],
  templateUrl: './audit-timeline.html',
  styleUrl: './audit-timeline.css'
})
export class VersionAuditTimeline implements OnChanges {
  private readonly versionService = inject(RosterVersionService);
  private readonly destroyRef = inject(DestroyRef);
  private loadToken = 0;

  @Input() versions: RosterVersionSummary[] = [];
  @Input() selectedVersionId: string | null = null;

  readonly scope = signal<string>('horizon');
  readonly actionFilter = signal<string>('ALL');
  readonly allEntries = signal<AuditEntry[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  readonly availableActions = computed(() =>
    [...new Set(this.allEntries().map(entry => entry.action))].sort()
  );
  readonly visibleEntries = computed(() => {
    const filter = this.actionFilter();
    const entries = this.allEntries();
    return filter === 'ALL'
      ? entries
      : entries.filter(entry => entry.action === filter);
  });

  ngOnChanges(changes: SimpleChanges): void {
    if (changes['selectedVersionId']) {
      this.scope.set(this.selectedVersionId ?? 'horizon');
    }
    if (changes['versions'] &&
        this.scope() !== 'horizon' &&
        !this.versions.some(version => version.id === this.scope())) {
      this.scope.set('horizon');
    }
    if (changes['versions'] || changes['selectedVersionId']) {
      this.reload();
    }
  }

  selectScope(event: Event): void {
    this.scope.set((event.currentTarget as HTMLSelectElement).value);
    this.actionFilter.set('ALL');
    this.reload();
  }

  selectActionFilter(event: Event): void {
    this.actionFilter.set((event.currentTarget as HTMLSelectElement).value);
  }

  reload(): void {
    const scope = this.scope();
    const token = ++this.loadToken;
    this.error.set(null);

    if (scope === 'horizon' && this.versions.length === 0) {
      this.allEntries.set([]);
      this.loading.set(false);
      return;
    }

    this.loading.set(true);
    const request: Observable<AuditEntry[]> = scope === 'horizon'
      ? forkJoin(this.versions.map(version =>
          this.versionService.listAudit('RosterVersion', version.id))).pipe(
          map(groups => groups.flat())
        )
      : this.versionService.listAudit('RosterVersion', scope);

    request.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: entries => {
        if (token !== this.loadToken) return;
        const sorted = [...entries].sort((left, right) =>
          Date.parse(right.timestamp) - Date.parse(left.timestamp));
        this.allEntries.set(sorted);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        if (token !== this.loadToken) return;
        this.loading.set(false);
        this.error.set(this.errorMessage(error));
      }
    });
  }

  versionNumber(entityId: string): number | null {
    return this.versions.find(version => version.id === entityId)?.versionNumber ?? null;
  }

  statusLabel(status: string): string {
    switch ((status ?? '').trim().toUpperCase()) {
      case 'DRAFT':
        return 'Draft';
      case 'PENDING_APPROVAL':
        return 'Pending approval';
      case 'PUBLISHED':
        return 'Published';
      case 'ARCHIVED':
        return 'Archived';
      default:
        return status;
    }
  }

  actorLabel(entry: AuditEntry): string {
    if (!entry.userId || entry.userId === '00000000-0000-0000-0000-000000000000') {
      return 'System';
    }
    return entry.userId;
  }

  actionLabel(action: string): string {
    switch ((action ?? '').toUpperCase()) {
      case 'CREATE_VERSION':
        return 'Version created';
      case 'NEW_VERSION':
        return 'New draft from version';
      case 'SUBMIT_FOR_APPROVAL':
        return 'Submitted for approval';
      case 'RETURN_TO_DRAFT':
        return 'Returned to draft';
      case 'PUBLISH':
        return 'Published';
      case 'ARCHIVE':
        return 'Archived';
      case 'EDIT_ASSIGNMENT':
        return 'Assignment edited';
      case 'LOCK_ASSIGNMENT':
        return 'Assignment locked';
      case 'UNLOCK_ASSIGNMENT':
        return 'Assignment unlocked';
      case 'DELETE_VERSION':
        return 'Version deleted';
      default:
        return action;
    }
  }

  changeSummary(entry: AuditEntry): string | null {
    if (!entry.changeJson) return null;
    let parsed: unknown;
    try {
      parsed = JSON.parse(entry.changeJson);
    } catch {
      return null;
    }
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return null;
    const change = parsed as Record<string, unknown>;

    if (entry.action === 'EDIT_ASSIGNMENT') {
      const before = change['before'] as Record<string, unknown> | undefined;
      const after = change['after'] as Record<string, unknown> | undefined;
      const from = typeof before?.['shiftCode'] === 'string'
        ? before['shiftCode'] as string
        : '—';
      const to = typeof after?.['shiftCode'] === 'string'
        ? after['shiftCode'] as string
        : '—';
      const date = typeof change['date'] === 'string' ? ` on ${change['date']}` : '';
      return `${from} → ${to}${date}`;
    }

    if (typeof change['fromStatus'] === 'string' && typeof change['toStatus'] === 'string') {
      const forced = change['forced'] === true ? ' (forced)' : '';
      return `${change['fromStatus']} → ${change['toStatus']}${forced}`;
    }

    if (entry.action === 'NEW_VERSION' && typeof change['sourceVersionNumber'] === 'number') {
      return `Copied from version ${change['sourceVersionNumber']}`;
    }

    if (entry.action === 'LOCK_ASSIGNMENT' || entry.action === 'UNLOCK_ASSIGNMENT') {
      const date = typeof change['date'] === 'string' ? ` on ${change['date']}` : '';
      return `${entry.action === 'LOCK_ASSIGNMENT' ? 'Locked' : 'Unlocked'}${date}`;
    }

    return null;
  }

  private errorMessage(error: unknown): string {
    if (error instanceof HttpErrorResponse) {
      const body = error.error as { error?: unknown } | null;
      if (typeof body?.error === 'string' && body.error.trim()) {
        return body.error;
      }
    }
    return 'Could not load the audit timeline.';
  }
}
