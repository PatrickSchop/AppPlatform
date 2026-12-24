import { Component, inject, OnInit, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet, Router } from '@angular/router';
import { CommonModule } from '@angular/common';
import { AUTH_CLIENT } from '@patrickschop/app-client-angular';
import type { AuthClient } from '@patrickschop/app-client';
import { TenantSwitcherComponent } from '@patrickschop/app-client-angular';
import { ToastComponent } from './shared/toast.component';
import { DatabaseAvailabilityService } from './shared/database-availability.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, CommonModule, ToastComponent, TenantSwitcherComponent],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss'
})
export class AppComponent implements OnInit {
  // @ts-ignore
  private auth = inject(AUTH_CLIENT);
  private router = inject(Router);
  private availability = inject(DatabaseAvailabilityService);

  accountName: string | null = null;
  sidenavOpen = true;

  /** False while the (serverless) database is resuming from a pause. */
  databaseAvailable = signal(false);

  async ngOnInit() {
    if (this.auth) {
      const account = this.auth.getAccount();
      this.accountName = account?.name || null;
    }

    await this.availability.waitUntilAvailable();
    this.databaseAvailable.set(true);
    // Initial navigation is disabled in app.config: the route guards query the database.
    this.router.initialNavigation();
  }

  signOut() {
    if (this.auth) {
      this.auth.signOut();
    }
  }
}
