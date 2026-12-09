import { Component, computed, inject, signal } from '@angular/core';
import { CrudService } from '../../crud/crud.service';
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
  private readonly crudService = inject(CrudService);
  readonly rosterService = inject(RosterService);
  readonly employeeNames = signal<Record<string, string>>({});
  readonly employeeNamesError = signal<string | null>(null);

  readonly hasUnresolvedEmployeeNames = computed(() => {
    const roster = this.rosterService.roster();
    const names = this.employeeNames();
    return roster?.some(assignment => !names[assignment.employeeId]) ?? false;
  });

  constructor() {
    this.crudService.options('employees').subscribe({
      next: employees => {
        this.employeeNames.set(Object.fromEntries(
          employees.map(employee => [employee.value, employee.label])
        ));
      },
      error: error => {
        console.error('Could not load employee names:', error);
        this.employeeNamesError.set('Could not load employee names. Is the backend running?');
      }
    });
  }
}