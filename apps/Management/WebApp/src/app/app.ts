import { Component, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import {
  AUTH_CLIENT, ConfigService, DatabaseStatusService, StartupComponent, TenantSwitcherComponent, ToastComponent,
} from '@patrickschop/app-client-angular';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, ToastComponent, TenantSwitcherComponent, StartupComponent],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss'
})
export class AppComponent {
  private auth = inject(AUTH_CLIENT, { optional: true });

  title = inject(ConfigService).get<string>('title', 'Management');
  accountName = signal(this.auth?.getAccount()?.name ?? null);
  protected readonly db = inject(DatabaseStatusService);

  constructor() {
    // The first navigation runs once the database answers: the route guards query it.
    void this.db.start();
  }

  signOut() {
    void this.auth?.signOut();
  }
}
