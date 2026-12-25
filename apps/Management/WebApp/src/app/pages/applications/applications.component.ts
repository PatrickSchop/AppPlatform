import { Component, inject, OnInit, signal } from '@angular/core';
import { CommonModule } from '@angular/common';
import { Router, RouterModule } from '@angular/router';
import { AdminService } from '../../services/admin.service';
import { ApplicationSummary } from '../../services/models';
import { ToastService } from '@patrickschop/app-client-angular';
import { getErrorMessage } from '../../shared/error-messages';

@Component({
  selector: 'app-applications',
  standalone: true,
  imports: [CommonModule, RouterModule],
  template: `
    <h2>Applications</h2>
    <div>
      @if (applications().length === 0) {
        <p>No applications found.</p>
      } @else {
        <table>
          <thead>
            <tr>
              <th>Name</th>
              <th>Tenancy</th>
              <th>Tenants</th>
              <th>Users</th>
              <th>Status</th>
            </tr>
          </thead>
          <tbody>
            @for (app of applications(); track app.id) {
              <tr (click)="navigate(app.id)" class="clickable">
                <td>
                  {{ app.displayName }}
                  <span class="key" title="Application key">{{ app.key }}</span>
                </td>
                <td><span class="badge">{{ app.tenancy }}</span></td>
                <td>{{ app.tenantCount }}</td>
                <td>{{ app.userCount }}</td>
                <td>
                  <span class="badge" [class.badge-success]="!app.isDisabled" [class.badge-muted]="app.isDisabled">{{ app.isDisabled ? 'Disabled' : 'Enabled' }}</span>
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
    </div>
  `,
  styles: [`
    .key {
      display: block;
      font-size: 0.75rem;
      color: var(--color-text-muted);
    }
  `]
})
export class ApplicationListComponent implements OnInit {
  private adminService = inject(AdminService);
  private toastService = inject(ToastService);
  private router = inject(Router);

  applications = signal<ApplicationSummary[]>([]);

  async ngOnInit(): Promise<void> {
    try {
      const apps = await this.adminService.getApplications();
      this.applications.set(apps);
    } catch (error) {
      this.toastService.show(getErrorMessage(error), 'error');
    }
  }

  navigate(appId: string): void {
    this.router.navigate(['/applications', appId]);
  }
}
