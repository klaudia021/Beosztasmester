import { Component, Input, computed, Signal } from '@angular/core';
import { AgGridAngular } from 'ag-grid-angular';
import { themeQuartz } from 'ag-grid-community';
import type { CellClassParams, ColDef } from 'ag-grid-community';
import type { Assignment } from '../roster.service';

interface RosterRow {
  employeeName: string;
  [date: string]: string;
}

@Component({
  selector: 'app-roster-grid',
  standalone: true,
  imports: [AgGridAngular],
  templateUrl: './roster-grid.html',
  styleUrl: './roster-grid.css'
})

export class RosterGrid {
  theme = themeQuartz;

  @Input({ required: true }) roster!: Signal<Assignment[] | null>;
  @Input({ required: true }) employeeNames!: Signal<Record<string, string>>;

  columnDefs = computed<ColDef<RosterRow>[]>(() => {
    const data = this.roster();
    if (!data) return [];

    const dates = [...new Set(data.map(a => a.date))].sort();

    return [
      { field: 'employeeName', headerName: 'Employee', pinned: 'left' },
      ...dates.map(date => ({
        field: date,
        headerName: date,
        cellClassRules: {
          'shift-day': (params: CellClassParams<RosterRow, string>) => params.value === 'D',
          'shift-afternoon': (params: CellClassParams<RosterRow, string>) => params.value === 'A',
          'shift-night': (params: CellClassParams<RosterRow, string>) => params.value === 'N',
          'shift-off': (params: CellClassParams<RosterRow, string>) => params.value === 'OFF'
        }
      }))
    ];
  });

  rowData = computed(() => {
    const data = this.roster();
    if (!data) return [];

    const employeeNames = this.employeeNames();
    const rowsByEmployee = new Map<string, RosterRow>();

    for (const assignment of data) {
      let row = rowsByEmployee.get(assignment.employeeId);
      if (!row) {
        row = { employeeName: employeeNames[assignment.employeeId] ?? 'Unknown employee' };
        rowsByEmployee.set(assignment.employeeId, row);
      }
      row[assignment.date] = assignment.shiftType;
    }

    return [...rowsByEmployee.values()];
  });
}