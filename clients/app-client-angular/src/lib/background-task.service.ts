import { Injectable, OnDestroy, signal, computed, inject } from '@angular/core';
import { toObservable } from '@angular/core/rxjs-interop';
import type { BackgroundTask } from '@patrickschop/app-client';
import { Observable } from 'rxjs';
import { TASK_POLLER } from './injection-tokens';

@Injectable({ providedIn: 'root' })
export class BackgroundTaskService implements OnDestroy {
  private poller = inject(TASK_POLLER);
  private tasksSignal = signal<readonly BackgroundTask[]>([]);

  readonly tasks = this.tasksSignal.asReadonly();
  readonly runningTasks = computed(() =>
    this.tasks().filter(t => t.status === 'Running')
  );
  readonly hasRunningTasks = computed(() => this.runningTasks().length > 0);
  readonly tasks$: Observable<readonly BackgroundTask[]>;

  constructor() {
    this.poller.subscribe((tasks: readonly BackgroundTask[]) => this.tasksSignal.set(tasks));
    this.tasks$ = toObservable(this.tasks);
  }

  async refresh(): Promise<void> {
    return this.poller.refresh();
  }

  expectTaskStart(): void {
    this.poller.expectTaskStart();
  }

  async createTask(
    taskType: string,
    taskData: unknown,
    description?: string,
    requiresNotification?: boolean
  ): Promise<string> {
    return this.poller.createTask(taskType, taskData, description, requiresNotification);
  }

  ngOnDestroy(): void {
    this.poller.stop();
  }
}
