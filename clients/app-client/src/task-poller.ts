import { ApiClient } from './api-client.js';

export interface BackgroundTask {
  id: string;
  taskType: string;
  status: 'New' | 'Resumed' | 'NotStarted' | 'Running' | 'Paused' | 'Completed' | 'Failed';
  statusMessage: string;
  completionPercentage: number;
  description: string;
  requiresNotification: boolean;
  createdDate: string;
  updatedDate: string;
  startedDate: string | null;
  completedDate: string | null;
}

export interface TaskPollerOptions {
  api: ApiClient;
  idleIntervalMs?: number;
  activeIntervalMs?: number;
  expectTaskStartMs?: number;
  autoStart?: boolean;
  /** Whether the server may be asked to run tasks now. False while nobody is signed in. */
  canCheck?: () => boolean;
}

/** A task that is still queued makes the poller ask again, at most this often. */
const RECHECK_MS = 5_000;

/** The task still has work ahead, so its status will change. */
const isPending = (task: BackgroundTask): boolean =>
  task.status === 'New' || task.status === 'Resumed' || task.status === 'NotStarted' || task.status === 'Running';

export class TaskPoller extends EventTarget {
  private api: ApiClient;
  private idleIntervalMs: number;
  private activeIntervalMs: number;
  private expectTaskStartMs: number;
  private _tasks: BackgroundTask[] = [];
  private pollTimer: ReturnType<typeof setTimeout> | null = null;
  private pollInFlight = false;
  private errorCount = 0;
  private currentIntervalMs: number;
  private expectTaskStartTimer: ReturnType<typeof setTimeout> | null = null;
  private isVisible = true;
  private running = false;
  private canCheck: () => boolean;
  private lastCheckAt = Number.NEGATIVE_INFINITY;

  readonly tasks!: readonly BackgroundTask[];

  constructor(options: TaskPollerOptions) {
    super();
    this.api = options.api;
    this.idleIntervalMs = options.idleIntervalMs ?? 30000;
    this.activeIntervalMs = options.activeIntervalMs ?? 1000;
    this.expectTaskStartMs = options.expectTaskStartMs ?? 10000;
    this.currentIntervalMs = this.idleIntervalMs;
    this.canCheck = options.canCheck ?? (() => true);

    Object.defineProperty(this, 'tasks', {
      get: () => this._tasks,
      enumerable: true,
    });

    if (options.autoStart !== false) {
      this.start();
    }

    document.addEventListener('visibilitychange', () => this.handleVisibilityChange());
  }

  start(): void {
    this.running = true;
    this.check();
    if (this.pollTimer !== null) return;
    this.schedulePoll();
  }

  stop(): void {
    this.running = false;
    if (this.pollTimer !== null) {
      clearTimeout(this.pollTimer);
      this.pollTimer = null;
    }
    if (this.expectTaskStartTimer !== null) {
      clearTimeout(this.expectTaskStartTimer);
      this.expectTaskStartTimer = null;
    }
  }

  async refresh(): Promise<void> {
    await this.poll();
  }

  /**
   * Call this after your own endpoint created or resumed a task: it makes the server run the task and
   * polls quickly for a while. createTask() does it for you.
   */
  expectTaskStart(): void {
    this.check();
    this.currentIntervalMs = this.activeIntervalMs;
    if (this.pollTimer !== null) {
      this.schedulePoll(); // the pending timer still has the slow interval
    }
    if (this.expectTaskStartTimer !== null) {
      clearTimeout(this.expectTaskStartTimer);
    }
    this.expectTaskStartTimer = setTimeout(() => {
      this.updatePollingInterval();
      this.expectTaskStartTimer = null;
    }, this.expectTaskStartMs);
  }

  async createTask(
    taskType: string,
    taskData: unknown,
    description = '',
    requiresNotification = false
  ): Promise<string> {
    const response = await this.api.post<{ taskId: string }>('tasks', {
      taskType,
      taskData,
      description,
      requiresNotification,
    });
    this.expectTaskStart();
    return response.taskId;
  }

  subscribe(listener: (tasks: readonly BackgroundTask[]) => void): () => void {
    const handler = (event: Event) => {
      if (event instanceof CustomEvent) {
        listener(event.detail);
      }
    };
    this.addEventListener('tasks', handler);
    return () => this.removeEventListener('tasks', handler);
  }

  /**
   * Asks the server to run waiting tasks, and to take over tasks whose worker stopped. Reading tasks
   * does not do that. Not awaited: the answer comes only when the tasks it started have finished.
   */
  private check(): void {
    if (!this.canCheck()) return;
    this.lastCheckAt = Date.now();
    void this.api.post('tasks/check').catch(() => {});
  }

  private async poll(): Promise<void> {
    if (this.pollInFlight) return;
    this.pollInFlight = true;

    try {
      const reading = this.api.get<BackgroundTask[]>('tasks');
      if (Date.now() - this.lastCheckAt >= this.idleIntervalMs) {
        this.check();
      }
      const tasks = await reading;
      if (tasks.some(t => t.status === 'New' || t.status === 'Resumed') && Date.now() - this.lastCheckAt >= RECHECK_MS) {
        this.check(); // still queued: the server had no free slot, or nobody asked it
      }
      this._tasks = tasks.sort((a, b) =>
        new Date(b.createdDate).getTime() - new Date(a.createdDate).getTime()
      );
      this.errorCount = 0;
      this.updatePollingInterval();
      this.dispatchEvent(new CustomEvent('tasks', { detail: this._tasks }));
    } catch {
      this.errorCount++;
      const backoffMs = Math.min(1000 * Math.pow(2, this.errorCount), 5 * 60 * 1000);
      this.currentIntervalMs = backoffMs;
    } finally {
      this.pollInFlight = false;
    }
  }

  private updatePollingInterval(): void {
    this.currentIntervalMs = this._tasks.some(isPending) ? this.activeIntervalMs : this.idleIntervalMs;
  }

  private schedulePoll(): void {
    if (this.pollTimer !== null) {
      clearTimeout(this.pollTimer);
    }
    this.pollTimer = setTimeout(() => {
      this.pollTimer = null;
      if (this.isVisible) {
        this.poll().finally(() => this.schedulePoll());
      }
    }, this.currentIntervalMs);
  }

  private handleVisibilityChange(): void {
    this.isVisible = !document.hidden;
    // A poller that was never started, or was stopped, must stay quiet when the tab comes back.
    if (this.isVisible && this.running) {
      this.check();
      this.poll().finally(() => {
        if (this.pollTimer === null && this.isVisible) {
          this.schedulePoll();
        }
      });
    }
  }
}
