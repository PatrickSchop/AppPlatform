import { Component, inject } from '@angular/core';
import { ToastService } from './toast.service';

@Component({
  selector: 'ps-toast',
  standalone: true,
  template: `
    <div class="ps-toast-container" aria-live="polite">
      @for (toast of toasts.toasts(); track toast.id) {
        <div class="ps-toast ps-toast-{{ toast.type }}" [attr.role]="toast.type === 'error' ? 'alert' : 'status'"
             (click)="toasts.remove(toast.id)">
          {{ toast.message }}
        </div>
      }
    </div>
  `,
})
export class ToastComponent {
  protected readonly toasts = inject(ToastService);
}
