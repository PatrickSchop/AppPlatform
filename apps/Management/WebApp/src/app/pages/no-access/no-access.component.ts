import { Component, inject } from '@angular/core';
import { CommonModule } from '@angular/common';
import { AUTH_CLIENT } from '@patrickschop/app-client-angular';

@Component({
  selector: 'app-no-access',
  standalone: true,
  imports: [CommonModule],
  templateUrl: './no-access.component.html',
  styleUrl: './no-access.component.scss'
})
export class NoAccessComponent {
  private auth = inject(AUTH_CLIENT);
  // From the ID token that MSAL validated. The access token is meant for the API, not for this app.
  private claims = this.auth?.getAccountClaims();

  accountName = this.auth?.getAccount()?.name ?? null;
  authError = this.auth?.getError() ?? null;
  oid = this.claims?.oid ?? null;
  tid = this.claims?.tid ?? null;

  /** AADSTS500011: the account's organisation has not been given access to the app yet. */
  get notConsented(): boolean {
    return !!this.authError?.includes('AADSTS500011');
  }

  switchAccount() {
    void this.auth?.switchAccount();
  }

  signOut() {
    void this.auth?.signOut();
  }

  copyToClipboard(text: string) {
    void navigator.clipboard.writeText(text);
  }
}
