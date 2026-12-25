import { AfterViewInit, Component, ElementRef, EventEmitter, Input, Output, signal, inject, viewChild } from '@angular/core';
import { CommonModule } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { ToastService } from '@patrickschop/app-client-angular';

@Component({
  selector: 'app-invite-dialog',
  standalone: true,
  imports: [CommonModule, FormsModule],
  host: { '(document:keydown.escape)': 'close.emit()' },
  template: `
    <div class="dialog-backdrop" (click)="close.emit()">
      <div #panel class="dialog" role="dialog" aria-modal="true" aria-label="Invitation Link" tabindex="-1"
           (click)="$event.stopPropagation()">
        <h3>Invitation Link</h3>

        <div class="notice notice-warning">
          This link will not be shown again. Anyone who opens it first can claim this user.
        </div>

        <div class="form-field">
          <label for="invite-url">Invitation URL</label>
          <div class="url-input-wrapper">
            <input id="invite-url" [(ngModel)]="urlDisplay" type="text" readonly />
            <button type="button" (click)="copyToClipboard()" class="btn-primary btn-copy">Copy</button>
          </div>
        </div>

        <p><strong>Expires:</strong> {{ expiresUtc }}</p>
        <p class="text-muted">Creating a new link revokes the old one.</p>

        <div class="dialog-actions">
          <button type="button" (click)="close.emit()" class="btn-secondary">Close</button>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .dialog:focus {
      outline: none;
    }
    h3 {
      margin-top: 0;
    }
    .url-input-wrapper {
      display: flex;
      gap: var(--space-2);
    }
    .url-input-wrapper input {
      flex: 1;
      min-width: 0;
      font-family: monospace;
      font-size: 0.75rem;
    }
  `]
})
export class InviteDialogComponent implements AfterViewInit {
  private panel = viewChild.required<ElementRef<HTMLElement>>('panel');

  /** Keyboard users continue inside the dialog, not behind it. */
  ngAfterViewInit(): void {
    this.panel().nativeElement.focus();
  }

  @Input() url: string = '';
  @Input() expiresUtc: string = '';
  @Output() close = new EventEmitter<void>();

  private toastService = inject(ToastService);
  urlDisplay = signal<string>('');

  ngOnInit(): void {
    this.urlDisplay.set(this.url);
  }

  async copyToClipboard(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.urlDisplay());
      this.toastService.show('Copied to clipboard', 'info');
    } catch (error) {
      this.toastService.show('Failed to copy', 'error');
    }
  }
}
