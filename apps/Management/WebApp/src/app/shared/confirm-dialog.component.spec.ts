import { TestBed } from '@angular/core/testing';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ConfirmDialogComponent } from './confirm-dialog.component';

function open() {
  const fixture = TestBed.createComponent(ConfirmDialogComponent);
  document.body.appendChild(fixture.nativeElement); // focus works only on attached elements
  const cancelled = vi.fn();
  const confirmed = vi.fn();
  fixture.componentInstance.cancelled.subscribe(cancelled);
  fixture.componentInstance.confirmed.subscribe(confirmed);
  fixture.detectChanges();
  return { element: fixture.nativeElement as HTMLElement, cancelled, confirmed };
}

describe('ConfirmDialogComponent', () => {
  afterEach(() => TestBed.resetTestingModule());

  it('moves the focus into the dialog', () => {
    const { element } = open();
    expect(document.activeElement).toBe(element.querySelector('[role="dialog"]'));
  });

  it('cancels on Escape', () => {
    const { cancelled, confirmed } = open();
    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(cancelled).toHaveBeenCalledOnce();
    expect(confirmed).not.toHaveBeenCalled();
  });

  it('confirms with the destructive button', () => {
    const { element, confirmed } = open();
    element.querySelector<HTMLButtonElement>('.btn-danger')!.click();
    expect(confirmed).toHaveBeenCalledOnce();
  });
});
