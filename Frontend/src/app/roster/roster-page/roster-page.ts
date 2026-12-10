import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { HorizonList } from '../horizon-list/horizon-list';
import { RunPanel } from '../run-panel/run-panel';
import { RosterGrid } from '../roster-grid/roster-grid';
import { RosterService } from '../roster.service';

@Component({
  selector: 'app-roster-page',
  standalone: true,
  imports: [DatePipe, HorizonList, RosterGrid, RunPanel],
  templateUrl: './roster-page.html',
  styleUrl: './roster-page.css'
})
export class RosterPage {
  readonly rosterService = inject(RosterService);

  readonly hasUnresolvedEmployeeNames = computed(() =>
    this.rosterService.roster()?.some(assignment => !assignment.employeeName?.trim()) ?? false
  );

  readonly isInfeasible = computed(() => this.rosterService.status() === 'INFEASIBLE');

  selectVersion(event: Event): void {
    const versionId = (event.currentTarget as HTMLSelectElement).value;
    if (versionId) this.rosterService.selectRosterVersion(versionId);
  }
}