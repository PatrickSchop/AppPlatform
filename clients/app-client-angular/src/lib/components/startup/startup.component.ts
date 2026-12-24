import { Component, inject, input } from '@angular/core';
import { DatabaseStatusService } from '../../database-status.service';

/**
 * What the app shows instead of its shell while the database resumes: a spinner, a message that
 * appears after 2 seconds (a warm database answers before then, so there is no flash), and on
 * failure the message plus a "Try again" button. It shows no content of its own when ready; the app
 * decides what to show then:
 *
 *   @if (db.status() === 'ready') { ...shell... } @else { <ps-startup message="..." /> }
 */
@Component({
  selector: 'ps-startup',
  standalone: true,
  template: `
    @if (db.status() === 'failed') {
      <div class="ps-startup ps-startup-failed" role="alert">
        <p class="ps-startup-message">{{ failedMessage() }}</p>
        <button type="button" class="ps-startup-retry" (click)="db.retry()">Try again</button>
      </div>
    } @else if (db.status() === 'waiting') {
      <div class="ps-startup" role="status">
        <div class="ps-startup-spinner" aria-hidden="true"></div>
        <p class="ps-startup-message ps-startup-message-delayed">{{ message() }}</p>
      </div>
    }
  `,
})
export class StartupComponent {
  protected readonly db = inject(DatabaseStatusService);
  readonly message = input('The application is starting up.');
  readonly failedMessage = input('The application did not start in time. Please try again.');
}
