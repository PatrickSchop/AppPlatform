import { ComponentFixture, TestBed } from '@angular/core/testing';
import { beforeEach, describe, it, expect, vi } from 'vitest';
import { ToastComponent } from './toast.component';
import { ToastService } from './toast.service';

describe('ToastService', () => {
  let service: ToastService;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    service = TestBed.inject(ToastService);
    vi.useFakeTimers();
  });

  it('should show two toasts with different ids and types', () => {
    service.show('a');
    service.show('b', 'error');

    const toasts = service.toasts();
    expect(toasts).toHaveLength(2);
    expect(toasts[0].message).toBe('a');
    expect(toasts[0].type).toBe('info');
    expect(toasts[1].message).toBe('b');
    expect(toasts[1].type).toBe('error');
    expect(toasts[0].id).not.toBe(toasts[1].id);
  });

  it('should remove toasts after duration', () => {
    service.show('a');
    service.show('b', 'error');

    expect(service.toasts()).toHaveLength(2);
    vi.advanceTimersByTime(5000);
    expect(service.toasts()).toHaveLength(0);
  });

  it('should respect custom duration', () => {
    service.show('x', 'info', 1000);

    expect(service.toasts()).toHaveLength(1);
    vi.advanceTimersByTime(1000);
    expect(service.toasts()).toHaveLength(0);
  });
});

describe('ToastComponent', () => {
  let component: ToastComponent;
  let fixture: ComponentFixture<ToastComponent>;
  let service: ToastService;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ToastComponent],
      providers: [ToastService],
    }).compileComponents();

    fixture = TestBed.createComponent(ToastComponent);
    component = fixture.componentInstance;
    service = TestBed.inject(ToastService);
    vi.useFakeTimers();
  });

  it('should render toast with error role and message', () => {
    service.show('hello', 'error');
    fixture.detectChanges();

    const toastEl = fixture.nativeElement.querySelector('.ps-toast.ps-toast-error');
    expect(toastEl).toBeTruthy();
    expect(toastEl.textContent).toContain('hello');
    expect(toastEl.getAttribute('role')).toBe('alert');
  });

  it('should remove toast on click', () => {
    service.show('hello', 'error');
    fixture.detectChanges();

    const toastEl = fixture.nativeElement.querySelector('.ps-toast');
    expect(service.toasts()).toHaveLength(1);

    toastEl.click();
    fixture.detectChanges();

    expect(service.toasts()).toHaveLength(0);
  });
});
