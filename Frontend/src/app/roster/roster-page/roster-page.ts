import { Component, computed, inject } from '@angular/core';
import { HorizonList } from '../horizon-list/horizon-list';
import { RosterGrid } from '../roster-grid/roster-grid';
import { RosterService } from '../roster.service';

@Component({
  selector: 'app-roster-page',
  standalone: true,
  imports: [HorizonList, RosterGrid],
  templateUrl: './roster-page.html'
})
export class RosterPage {
  readonly rosterService = inject(RosterService);

  readonly hasUnresolvedEmployeeNames = computed(() =>
    this.rosterService.roster()?.some(assignment => !assignment.employeeName?.trim()) ?? false
  );
}