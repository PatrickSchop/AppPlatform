import { AfterViewInit, Component, ElementRef, input, output, viewChild } from '@angular/core';

@Component({
  selector: 'app-confirm-dialog',
  standalone: true,
  host: { '(document:keydown.escape)': 'onCancel()' },
  template: `
    <div class="dialog-backdrop" (click)="onCancel()">
      <div #panel class="dialog" role="dialog" aria-modal="true" [attr.aria-label]="title()" tabindex="-1"
           (click)="$event.stopPropagation()">
        <h2>{{ title() }}</h2>
        <p class="text-muted">{{ message() }}</p>
        <div class="dialog-actions">
          <button type="button" (click)="onCancel()" class="btn-secondary">{{ cancelLabel() }}</button>
          <button type="button" (click)="onConfirm()" class="btn-danger">{{ confirmLabel() }}</button>
        </div>
      </div>
    </div>
  `,
  styles: [`
    .dialog {
      max-width: 25rem;
    }
    .dialog:focus {
      outline: none;
    }
    h2 {
      margin-top: 0;
    }
  `]
})
export class ConfirmDialogComponent implements AfterViewInit {
  private panel = viewChild.required<ElementRef<HTMLElement>>('panel');

  /** Keyboard users continue inside the dialog, not behind it. */
  ngAfterViewInit(): void {
    this.panel().nativeElement.focus();
  }

  title = input<string>('Confirm');
  message = input<string>('Are you sure?');
  confirmLabel = input<string>('Delete');
  cancelLabel = input<string>('Cancel');

  confirmed = output<void>();
  cancelled = output<void>();

  onConfirm(): void {
    this.confirmed.emit();
  }

  onCancel(): void {
    this.cancelled.emit();
  }
}
