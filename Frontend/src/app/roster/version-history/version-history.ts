import { DatePipe } from '@angular/common';
import { HttpErrorResponse } from '@angular/common/http';
import {
  Component,
  DestroyRef,
  ElementRef,
  EventEmitter,
  Input,
  Output,
  ViewChild,
  computed,
  inject,
  signal
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import type { Observable } from 'rxjs';
import type { RuleViolation, ValidationResult } from '../roster-edit.service';
import { RosterService } from '../roster.service';
import { RosterVersionService } from '../roster-version.service';
import type { RosterVersionSummary } from '../solver-run.service';

export interface NotifiedEmployee {
  employeeId: string;
  employeeName: string;
}

export interface CompareRequest {
  versionAId: string;
  versionBId: string;
}

@Component({
  selector: 'app-version-history',
  standalone: true,
  imports: [DatePipe],
  templateUrl: './version-history.html',
  styleUrl: './version-history.css'
})
export class VersionHistory {
  private readonly versionService = inject(RosterVersionService);
  private readonly rosterService = inject(RosterService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);

  @Input() horizonId: string | null = null;
  @Input() versions: RosterVersionSummary[] = [];

  @Output() changed = new EventEmitter<void>();
  @Output() compareRequested = new EventEmitter<CompareRequest>();
  @Output() auditRequested = new EventEmitter<string>();

  @ViewChild('publishDialog') private publishDialog?: ElementRef<HTMLDialogElement>;
  @ViewChild('deleteDialog') private deleteDialog?: ElementRef<HTMLDialogElement>;

  readonly busyKey = signal<string | null>(null);
  readonly actionError = signal<string | null>(null);
  readonly actionMessage = signal<string | null>(null);
  readonly deleteTarget = signal<RosterVersionSummary | null>(null);
  readonly deleteSubmitting = signal(false);
  readonly deleteError = signal<string | null>(null);

  readonly publishTarget = signal<RosterVersionSummary | null>(null);
  readonly publishValidation = signal<ValidationResult | null>(null);
  readonly publishValidationLoading = signal(false);
  readonly publishValidationError = signal<string | null>(null);
  readonly publishForce = signal(false);
  readonly publishReason = signal('');
  readonly publishSubmitting = signal(false);
  readonly publishError = signal<string | null>(null);

  readonly notifiedEmployees = signal<NotifiedEmployee[] | null>(null);
  readonly notifiedLoading = signal(false);
  readonly notifiedError = signal<string | null>(null);
  readonly notifiedBasis = signal<'changes' | 'all' | 'none'>('none');
  readonly previousPublished = signal<RosterVersionSummary | null>(null);

  readonly hardViolations = computed<RuleViolation[]>(() =>
    this.publishValidation()?.hardViolations ?? []
  );
  readonly hasHardViolations = computed(() => this.hardViolations().length > 0);
  readonly publishDisabled = computed(() => {
    if (this.publishSubmitting()) return true;
    if (this.publishValidationLoading()) return true;
    if (this.publishValidationError() !== null) return true;
    if (this.publishValidation() === null) return true;
    if (!this.hasHardViolations()) return false;
    return !this.publishForce() || !this.publishReason().trim();
  });
  readonly publishBlockedMessage = computed(() => {
    if (this.publishValidationLoading()) return 'Validating roster…';
    if (this.publishValidationError() !== null) return this.publishValidationError();
    if (this.publishValidation() === null) return 'Loading validation…';
    if (this.hasHardViolations() && !this.publishForce()) {
      return 'Resolve the remaining hard violations or enable force publish.';
    }
    if (this.hasHardViolations() && !this.publishReason().trim()) {
      return 'A reason is required to force publish.';
    }
    return null;
  });

  normaliseStatus(status: string | null | undefined): string {
    return (status ?? '').trim().toUpperCase();
  }

  statusLabel(status: string | null | undefined): string {
    switch (this.normaliseStatus(status)) {
      case 'DRAFT':
        return 'Draft';
      case 'PENDING_APPROVAL':
        return 'Pending approval';
      case 'PUBLISHED':
        return 'Published';
      case 'ARCHIVED':
        return 'Archived';
      default:
        return status ?? 'Unknown';
    }
  }

  statusClass(status: string | null | undefined): string {
    return `status-chip status-${this.normaliseStatus(status).toLowerCase().replace(/_/g, '-')}`;
  }

  canSubmit(version: RosterVersionSummary): boolean {
    return this.canTransition(version, 'PENDING_APPROVAL', 'DRAFT');
  }

  canPublish(version: RosterVersionSummary): boolean {
    return this.canTransition(version, 'PUBLISHED', 'PENDING_APPROVAL');
  }

  canArchive(version: RosterVersionSummary): boolean {
    return this.canTransition(version, 'ARCHIVED', 'PUBLISHED');
  }

  canReturnToDraft(version: RosterVersionSummary): boolean {
    return this.canTransition(version, 'DRAFT', 'PENDING_APPROVAL');
  }

  isBusy(version: RosterVersionSummary, action: string): boolean {
    return this.busyKey() === `${action}:${version.id}`;
  }

  creatorLabel(version: RosterVersionSummary): string {
    const createdBy = (version.createdBy ?? '').trim();
    const engine = this.engineLabel(version.solverId);
    if (!createdBy) return engine ?? '—';
    if (createdBy.toLowerCase() === 'solver') {
      return engine ?? 'Solver';
    }
    if (engine && /^solver\b/i.test(createdBy)) {
      return `${createdBy} (${engine})`;
    }
    return createdBy;
  }

  sourceLabel(version: RosterVersionSummary): string {
    const source = (version.source ?? '').trim();
    const normalized = source.toLowerCase();
    if (normalized === 'cpsat' || normalized === 'cp-sat' || normalized === 'greedy') {
      return this.engineLabel(source) ?? source;
    }
    if (normalized === 'solver') {
      return this.engineLabel(version.solverId) ?? 'Solver';
    }
    if (normalized === 'manual') return 'Manual';
    if (normalized === 'copy') return 'Copy';
    return source || '—';
  }

  private engineLabel(solverId: string | null | undefined): string | null {
    const normalized = (solverId ?? '').trim().toLowerCase();
    switch (normalized) {
      case 'cpsat':
      case 'cp-sat':
      case 'cp_sat':
        return 'CP-SAT';
      case 'greedy':
      case 'greedy-baseline':
        return 'Greedy';
      default:
        return null;
    }
  }

  openVersion(version: RosterVersionSummary): void {
    if (!this.horizonId) return;
    this.rosterService.openRosterVersion(this.horizonId, version.id);
    void this.router.navigate(['/roster']);
  }

  compareVersion(version: RosterVersionSummary): void {
    const sorted = [...this.versions].sort(
      (left, right) => left.versionNumber - right.versionNumber
    );
    const index = sorted.findIndex(item => item.id === version.id);
    const other = sorted[index - 1] ?? sorted[index + 1] ?? version;
    this.compareRequested.emit({
      versionAId: other.id,
      versionBId: version.id
    });
  }

  requestAudit(version: RosterVersionSummary): void {
    this.auditRequested.emit(version.id);
  }

  createNewDraft(version: RosterVersionSummary): void {
    this.runAction(
      version,
      'new-version',
      () => this.versionService.createNewVersion(version.id),
      result => `Draft version ${result.versionNumber} created from version ${version.versionNumber}.`
    );
  }

  submitForApproval(version: RosterVersionSummary): void {
    this.runAction(
      version,
      'submit',
      () => this.versionService.submitForApproval(version.id),
      () => `Version ${version.versionNumber} submitted for approval.`
    );
  }

  returnToDraft(version: RosterVersionSummary): void {
    this.runAction(
      version,
      'return',
      () => this.versionService.returnToDraft(version.id),
      () => `Version ${version.versionNumber} returned to draft.`
    );
  }

  archiveVersion(version: RosterVersionSummary): void {
    this.runAction(
      version,
      'archive',
      () => this.versionService.archiveVersion(version.id),
      () => `Version ${version.versionNumber} archived.`
    );
  }

  openDeleteDialog(version: RosterVersionSummary): void {
    this.deleteTarget.set(version);
    this.deleteSubmitting.set(false);
    this.deleteError.set(null);
    const dialog = this.deleteDialog?.nativeElement;
    if (dialog && !dialog.open && typeof dialog.showModal === 'function') {
      dialog.showModal();
    }
  }

  confirmDelete(): void {
    const target = this.deleteTarget();
    if (!target || this.deleteSubmitting()) return;

    this.deleteSubmitting.set(true);
    this.deleteError.set(null);
    this.versionService
      .deleteVersion(target.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.deleteSubmitting.set(false);
          this.actionError.set(null);
          this.actionMessage.set(`Version ${target.versionNumber} deleted.`);
          this.closeDeleteDialog();
          this.changed.emit();
        },
        error: (error: unknown) => {
          this.deleteSubmitting.set(false);
          this.deleteError.set(
            this.errorMessage(error, 'Could not delete this roster version.')
          );
        }
      });
  }

  cancelDelete(): void {
    if (this.deleteSubmitting()) return;
    this.closeDeleteDialog();
  }

  closeDeleteDialog(): void {
    const dialog = this.deleteDialog?.nativeElement;
    if (dialog?.open && typeof dialog.close === 'function') {
      dialog.close();
    } else {
      this.onDeleteDialogClosed();
    }
  }

  preventDeleteCancelWhileDeleting(event: Event): void {
    if (this.deleteSubmitting()) {
      event.preventDefault();
    }
  }

  onDeleteDialogClosed(): void {
    if (this.deleteSubmitting()) return;
    this.deleteTarget.set(null);
    this.deleteError.set(null);
  }

  openPublishDialog(version: RosterVersionSummary): void {
    this.publishTarget.set(version);
    this.publishValidation.set(null);
    this.publishValidationLoading.set(true);
    this.publishValidationError.set(null);
    this.publishForce.set(false);
    this.publishReason.set('');
    this.publishSubmitting.set(false);
    this.publishError.set(null);
    this.notifiedEmployees.set(null);
    this.notifiedLoading.set(true);
    this.notifiedError.set(null);
    this.notifiedBasis.set('none');
    this.previousPublished.set(null);

    const dialog = this.publishDialog?.nativeElement;
    if (dialog && !dialog.open && typeof dialog.showModal === 'function') {
      dialog.showModal();
    }

    this.versionService
      .validateVersion(version.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: validation => {
          if (this.publishTarget()?.id !== version.id) return;
          this.publishValidation.set(validation);
          this.publishValidationLoading.set(false);
        },
        error: (error: unknown) => {
          if (this.publishTarget()?.id !== version.id) return;
          this.publishValidationLoading.set(false);
          this.publishValidationError.set(
            this.errorMessage(error, 'Could not validate this roster version.')
          );
        }
      });

    this.loadNotifiedEmployees(version);
  }

  private loadNotifiedEmployees(version: RosterVersionSummary): void {
    const previous = [...this.versions]
      .filter(item =>
        item.id !== version.id && this.normaliseStatus(item.status) === 'PUBLISHED')
      .sort((left, right) => right.versionNumber - left.versionNumber)[0] ?? null;
    this.previousPublished.set(previous);

    if (previous) {
      this.notifiedBasis.set('changes');
      this.versionService
        .compareVersions(previous.id, version.id)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: diff => {
            if (this.publishTarget()?.id !== version.id) return;
            const byId = new Map<string, NotifiedEmployee>();
            for (const change of diff.changes) {
              if (!byId.has(change.employeeId)) {
                byId.set(change.employeeId, {
                  employeeId: change.employeeId,
                  employeeName: change.employeeName?.trim() || change.employeeId
                });
              }
            }
            this.notifiedEmployees.set(
              [...byId.values()].sort((left, right) =>
                left.employeeName.localeCompare(right.employeeName))
            );
            this.notifiedLoading.set(false);
          },
          error: (error: unknown) => {
            if (this.publishTarget()?.id !== version.id) return;
            this.notifiedLoading.set(false);
            this.notifiedError.set(
              this.errorMessage(error, 'Could not determine the employees affected by this version.')
            );
          }
        });
      return;
    }

    this.notifiedBasis.set('all');
    this.versionService
      .getVersion(version.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: roster => {
          if (this.publishTarget()?.id !== version.id) return;
          const byId = new Map<string, NotifiedEmployee>();
          for (const assignment of roster.assignments) {
            if (!byId.has(assignment.employeeId)) {
              byId.set(assignment.employeeId, {
                employeeId: assignment.employeeId,
                employeeName: assignment.employeeName?.trim() || assignment.employeeId
              });
            }
          }
          this.notifiedEmployees.set(
            [...byId.values()].sort((left, right) =>
              left.employeeName.localeCompare(right.employeeName))
          );
          this.notifiedLoading.set(false);
        },
        error: (error: unknown) => {
          if (this.publishTarget()?.id !== version.id) return;
          this.notifiedLoading.set(false);
          this.notifiedError.set(
            this.errorMessage(error, 'Could not load the employees assigned in this version.')
          );
        }
      });
  }

  updatePublishForce(event: Event): void {
    this.publishForce.set((event.currentTarget as HTMLInputElement).checked);
  }

  setPublishForce(force: boolean): void {
    this.publishForce.set(force);
  }

  updatePublishReason(event: Event): void {
    this.publishReason.set((event.currentTarget as HTMLTextAreaElement).value);
  }

  setPublishReason(reason: string): void {
    this.publishReason.set(reason);
  }

  confirmPublish(): void {
    const target = this.publishTarget();
    if (!target || this.publishDisabled() || this.publishSubmitting()) return;

    this.publishSubmitting.set(true);
    this.publishError.set(null);
    const force = this.hasHardViolations() && this.publishForce();
    const reason = this.publishReason().trim();
    this.versionService
      .publishVersion(target.id, { force, reason: reason || undefined })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.publishSubmitting.set(false);
          this.actionError.set(null);
          this.actionMessage.set(`Version ${result.versionNumber} published.`);
          this.closePublishDialog();
          this.changed.emit();
        },
        error: (error: unknown) => {
          this.publishSubmitting.set(false);
          this.publishError.set(
            this.errorMessage(error, 'Could not publish this roster version.')
          );
        }
      });
  }

  cancelPublish(): void {
    if (this.publishSubmitting()) return;
    this.closePublishDialog();
  }

  closePublishDialog(): void {
    const dialog = this.publishDialog?.nativeElement;
    if (dialog?.open && typeof dialog.close === 'function') {
      dialog.close();
    } else {
      this.onPublishDialogClosed();
    }
  }

  preventCancelWhilePublishing(event: Event): void {
    if (this.publishSubmitting()) {
      event.preventDefault();
    }
  }

  onPublishDialogClosed(): void {
    if (this.publishSubmitting()) return;
    this.publishTarget.set(null);
    this.publishValidation.set(null);
    this.publishValidationLoading.set(false);
    this.publishValidationError.set(null);
    this.publishForce.set(false);
    this.publishReason.set('');
    this.publishError.set(null);
    this.notifiedEmployees.set(null);
    this.notifiedLoading.set(false);
    this.notifiedError.set(null);
    this.notifiedBasis.set('none');
    this.previousPublished.set(null);
  }

  private runAction(
    version: RosterVersionSummary,
    action: string,
    request: () => Observable<RosterVersionSummary>,
    successMessage: (result: RosterVersionSummary) => string
  ): void {
    const key = `${action}:${version.id}`;
    if (this.busyKey()) return;
    this.busyKey.set(key);
    this.actionError.set(null);
    this.actionMessage.set(null);
    request()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: result => {
          this.busyKey.set(null);
          this.actionMessage.set(successMessage(result));
          this.changed.emit();
        },
        error: (error: unknown) => {
          this.busyKey.set(null);
          this.actionError.set(
            this.errorMessage(error, 'The version action failed. Please try again.')
          );
        }
      });
  }

  private canTransition(
    version: RosterVersionSummary,
    target: string,
    fallbackSource: string
  ): boolean {
    const transitions = version.allowedTransitions;
    if (transitions) {
      return transitions
        .map(status => this.normaliseStatus(status))
        .includes(target);
    }
    return this.normaliseStatus(version.status) === fallbackSource;
  }

  private errorMessage(error: unknown, fallback: string): string {
    if (error instanceof HttpErrorResponse) {
      const body = error.error as { error?: unknown } | null;
      if (typeof body?.error === 'string' && body.error.trim()) {
        return body.error;
      }
      if (typeof error.error === 'string' && error.error.trim()) {
        return error.error;
      }
    }
    return fallback;
  }
}
