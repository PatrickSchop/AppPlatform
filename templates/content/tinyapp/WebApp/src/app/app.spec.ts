import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { AppComponent } from './app';
import { APP_CONFIG, API_CLIENT, AUTH_CLIENT, BackgroundTaskService, DATABASE_WAIT_OPTIONS, DatabaseStatusService } from '@patrickschop/app-client-angular';
import { signal } from '@angular/core';

async function setup(auth: unknown, get: (path: string) => Promise<unknown> = async () => ({ status: 'ok', database: 'skipped' })) {
  TestBed.configureTestingModule({
    imports: [AppComponent],
    providers: [
      provideRouter([]),
      { provide: APP_CONFIG, useValue: { title: 'Test App' } },
      { provide: AUTH_CLIENT, useValue: auth },
      { provide: API_CLIENT, useValue: { get } },
      {
        provide: BackgroundTaskService,
        useValue: { tasks: signal([]), runningTasks: signal([]), hasRunningTasks: signal(false) }
      }
    ]
  });
  const initialNavigation = vi
    .spyOn(TestBed.inject(Router), 'initialNavigation')
    .mockImplementation(() => {});
  const fixture = TestBed.createComponent(AppComponent);
  fixture.detectChanges();
  await TestBed.inject(DatabaseStatusService).start();
  fixture.detectChanges();
  return { fixture, initialNavigation };
}

describe('AppComponent', () => {
  beforeEach(() => {
    TestBed.resetTestingModule();
  });

  it('shows the configured title and real navigation links', async () => {
    const { fixture } = await setup(null);
    const el = fixture.nativeElement as HTMLElement;

    expect(el.querySelector('h1')!.textContent).toBe('Test App');
    const hrefs = Array.from(el.querySelectorAll('.nav-link')).map(a => a.getAttribute('href'));
    expect(hrefs).toEqual(['/', '/example']);
  });

  it('offers sign-out to a signed-in user', async () => {
    const signOut = vi.fn();
    const { fixture } = await setup({ getAccount: () => ({ name: 'P' }), signOut });
    const el = fixture.nativeElement as HTMLElement;

    expect(el.querySelector('.account-name')!.textContent).toBe('P');
    (el.querySelector('.sign-out-btn') as HTMLElement).click();
    expect(signOut).toHaveBeenCalled();
  });

  it('offers sign-in to a signed-out user, and nothing when auth is not configured', async () => {
    const signedOut = await setup({ getAccount: () => null });
    expect(signedOut.fixture.nativeElement.querySelector('.sign-out-btn')!.textContent).toBe('Sign In');
    TestBed.resetTestingModule();
    const noAuth = await setup(null);
    expect(noAuth.fixture.nativeElement.querySelector('.sign-out-btn')).toBeNull();
  });

  it('shows the startup screen while the database is unavailable, then the retry button after timeout', async () => {
    TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [
        provideRouter([]),
        { provide: APP_CONFIG, useValue: { title: 'Test App' } },
        { provide: AUTH_CLIENT, useValue: null },
        { provide: API_CLIENT, useValue: { get: async () => ({ status: 'ok', database: 'unavailable' }) } },
        { provide: DATABASE_WAIT_OPTIONS, useValue: { delaysMs: [1], timeoutMs: 20 } },
        {
          provide: BackgroundTaskService,
          useValue: { tasks: signal([]), runningTasks: signal([]), hasRunningTasks: signal(false) }
        }
      ]
    });
    vi.spyOn(TestBed.inject(Router), 'initialNavigation').mockImplementation(() => {});

    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.ps-startup')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.app-container')).toBeNull();

    // Wait for the timeout (delaysMs 1ms + timeoutMs 20ms + retries); the failed state then shows the retry button.
    await new Promise(resolve => setTimeout(resolve, 80));
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.ps-startup-retry')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.app-container')).toBeNull();
  });

  it('renders the shell and triggers initialNavigation once when the database answers', async () => {
    TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [
        provideRouter([]),
        { provide: APP_CONFIG, useValue: { title: 'Test App' } },
        { provide: AUTH_CLIENT, useValue: null },
        { provide: API_CLIENT, useValue: { get: async () => ({ status: 'ok', database: 'ok' }) } },
        {
          provide: BackgroundTaskService,
          useValue: { tasks: signal([]), runningTasks: signal([]), hasRunningTasks: signal(false) }
        }
      ]
    });
    const initialNavigation = vi
      .spyOn(TestBed.inject(Router), 'initialNavigation')
      .mockImplementation(() => {});

    const fixture = TestBed.createComponent(AppComponent);
    await TestBed.inject(DatabaseStatusService).start();
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')!.textContent).toBe('Test App');
    expect(el.querySelector('.app-container')).not.toBeNull();
    expect(initialNavigation).toHaveBeenCalledOnce();
  });
});
