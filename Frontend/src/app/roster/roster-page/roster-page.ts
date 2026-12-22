import { DatePipe } from '@angular/common';
import {
  afterNextRender,
  Component,
  computed,
  ElementRef,
  inject,
  Injector,
  ViewChild
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { HorizonList } from '../horizon-list/horizon-list';
import { RunPanel } from '../run-panel/run-panel';
import { RosterGrid } from '../roster-grid/roster-grid';
import { RosterService } from '../roster.service';

@Component({
  selector: 'app-roster-page',
  standalone: true,
  imports: [DatePipe, HorizonList, RosterGrid, RunPanel, RouterLink],
  templateUrl: './roster-page.html',
  styleUrl: './roster-page.css'
})
export class RosterPage {
  readonly rosterService = inject(RosterService);
  private readonly injector = inject(Injector);
  @ViewChild('rosterVersions') private rosterVersions?: ElementRef<HTMLElement>;

  constructor() {
    this.rosterService.scrollToVersions$
      .pipe(takeUntilDestroyed())
      .subscribe(() => {
        afterNextRender(
          () => this.rosterVersions?.nativeElement.scrollIntoView({
            behavior: 'smooth',
            block: 'start'
          }),
          { injector: this.injector }
        );
      });
  }

  readonly hasUnresolvedEmployeeNames = computed(() =>
    this.rosterService.roster()?.some(assignment => !assignment.employeeName?.trim()) ?? false
  );

  readonly isInfeasible = computed(() => this.rosterService.status() === 'INFEASIBLE');
  readonly infeasibilityReasons = computed(() =>
    this.rosterService.latestRun()?.infeasibilityReasons ?? []
  );
  readonly suggestedFixes = computed(() =>
    this.rosterService.latestRun()?.suggestedFixes ?? []
  );
  readonly conflicts = computed(() => this.rosterService.latestRun()?.conflicts ?? []);

  selectVersion(event: Event): void {
    const versionId = (event.currentTarget as HTMLSelectElement).value;
    if (versionId) this.rosterService.selectRosterVersion(versionId);
  }
}