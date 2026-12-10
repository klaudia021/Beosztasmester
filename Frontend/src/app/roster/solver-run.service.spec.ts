import { HttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { vi } from 'vitest';
import { SolverRunService, type SolverRunStatus } from './solver-run.service';

describe('SolverRunService', () => {
  let service: SolverRunService;
  let get: ReturnType<typeof vi.fn>;

  beforeEach(() => {
    get = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        SolverRunService,
        { provide: HttpClient, useValue: { get } }
      ]
    });
    service = TestBed.inject(SolverRunService);
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('polls every 1.5 seconds and completes on a terminal status', async () => {
    const running: SolverRunStatus = {
      status: 'RUNNING',
      horizonId: 'horizon-1',
      elapsedSec: 1.5,
      bestObjective: 90,
      lowerBound: 70,
      gapPercent: 22.2,
      rosterVersionId: null,
      quality: 'NONE',
      isDemo: false,
      error: null
    };
    const timedOut: SolverRunStatus = {
      ...running,
      status: 'FEASIBLE_TIMEOUT',
      elapsedSec: 30,
      quality: 'FEASIBLE'
    };
    get.mockReturnValueOnce(of(running)).mockReturnValueOnce(of(timedOut));

    vi.useFakeTimers();
    const responses: SolverRunStatus[] = [];
    let completed = false;
    service.pollRun('run-1').subscribe({
      next: response => responses.push(response),
      complete: () => completed = true
    });

    await vi.advanceTimersByTimeAsync(1);
    expect(get).toHaveBeenCalledTimes(1);
    expect(responses.map(response => response.status)).toEqual(['RUNNING']);
    expect(completed).toBe(false);

    await vi.advanceTimersByTimeAsync(1499);
    expect(get).toHaveBeenCalledTimes(2);
    expect(responses.map(response => response.status)).toEqual(['RUNNING', 'FEASIBLE_TIMEOUT']);
    expect(completed).toBe(true);
  });
});
