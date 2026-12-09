import { Component, Input, computed, inject } from '@angular/core';
import { RosterService } from '../roster.service';

@Component({
  selector: 'app-job-trigger',
  standalone: true,
  imports: [],
  templateUrl: './job-trigger.html'
})
export class JobTrigger {
  private readonly rosterService = inject(RosterService);

  @Input({ required: true }) horizonId!: string;
  @Input() disabled = false;

  readonly isBusy = computed(() => {
    const status = this.rosterService.status();
    return status === 'QUEUED' || status === 'RUNNING';
  });

  start() {
    this.rosterService.generate(this.horizonId);
  }
}