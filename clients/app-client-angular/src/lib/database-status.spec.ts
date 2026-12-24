import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { describe, expect, it, vi } from 'vitest';
import { API_CLIENT } from './injection-tokens';
import { DatabaseStatusService, DATABASE_WAIT_OPTIONS } from './database-status.service';
import { StartupComponent } from './components/startup/startup.component';

function setup(get: any, options?: any) {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      { provide: API_CLIENT, useValue: { get } },
      ...(options ? [{ provide: DATABASE_WAIT_OPTIONS, useValue: options }] : []),
    ],
  });
  const initialNavigation = vi
    .spyOn(TestBed.inject(Router), 'initialNavigation')
    .mockImplementation(() => {});
  const service = TestBed.inject(DatabaseStatusService);
  return { service, initialNavigation };
}

describe('DatabaseStatusService', () => {
  it('ready with one initialNavigation call', async () => {
    const get = vi.fn(async () => ({ status: 'ok', database: 'ok' }));
    const { service, initialNavigation } = setup(get);

    await service.start();

    expect(service.status()).toBe('ready');
    expect(initialNavigation).toHaveBeenCalledOnce();
  });

  it('start() twice makes only one initialNavigation call', async () => {
    const get = vi.fn(async () => ({ status: 'ok', database: 'ok' }));
    const { service, initialNavigation } = setup(get);

    await service.start();
    await service.start();

    expect(service.status()).toBe('ready');
    expect(initialNavigation).toHaveBeenCalledOnce();
  });

  it('failed when get always returns unavailable', async () => {
    const get = vi.fn(async () => ({ status: 'ok', database: 'unavailable' }));
    const { service, initialNavigation } = setup(
      get,
      { delaysMs: [1], timeoutMs: 50 },
    );

    await service.start();

    expect(service.status()).toBe('failed');
    expect(initialNavigation).not.toHaveBeenCalled();
  });

  it('retry after failed with ok response', async () => {
    let shouldFail = true;
    const get = vi.fn(async () => {
      if (shouldFail) {
        return { status: 'ok', database: 'unavailable' };
      }
      return { status: 'ok', database: 'ok' };
    });
    const { service, initialNavigation } = setup(
      get,
      { delaysMs: [1], timeoutMs: 50 },
    );

    await service.start();
    expect(service.status()).toBe('failed');
    expect(initialNavigation).not.toHaveBeenCalled();

    shouldFail = false;
    await service.retry();

    expect(service.status()).toBe('ready');
    expect(initialNavigation).toHaveBeenCalledOnce();
  });
});

describe('StartupComponent', () => {
  it('shows spinner while waiting', async () => {
    const get = vi.fn(async () => new Promise(() => {})); // never resolves
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: API_CLIENT, useValue: { get } },
        { provide: DATABASE_WAIT_OPTIONS, useValue: { delaysMs: [1], timeoutMs: 50 } },
      ],
    });
    const service = TestBed.inject(DatabaseStatusService);

    const fixture = TestBed.createComponent(StartupComponent);
    void service.start();
    fixture.detectChanges();

    const spinner = fixture.nativeElement.querySelector('.ps-startup-spinner');
    expect(spinner).toBeTruthy();
  });

  it('shows retry button when failed', async () => {
    const get = vi.fn(async () => ({ status: 'ok', database: 'unavailable' }));
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: API_CLIENT, useValue: { get } },
        { provide: DATABASE_WAIT_OPTIONS, useValue: { delaysMs: [1], timeoutMs: 50 } },
      ],
    });
    const service = TestBed.inject(DatabaseStatusService);
    const retrySpyOn = vi.spyOn(service, 'retry');

    const fixture = TestBed.createComponent(StartupComponent);
    await service.start();
    fixture.detectChanges();

    const retryButton = fixture.nativeElement.querySelector('.ps-startup-retry');
    expect(retryButton).toBeTruthy();

    retryButton.click();
    expect(retrySpyOn).toHaveBeenCalled();
  });

  it('renders nothing when ready', async () => {
    const get = vi.fn(async () => ({ status: 'ok', database: 'ok' }));
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: API_CLIENT, useValue: { get } },
      ],
    });
    const service = TestBed.inject(DatabaseStatusService);

    const fixture = TestBed.createComponent(StartupComponent);
    await service.start();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent.trim()).toBe('');
  });
});
