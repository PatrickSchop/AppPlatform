import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { describe, it, expect, vi } from 'vitest';
import {
  API_CLIENT, APP_CONFIG, AUTH_CLIENT, DATABASE_WAIT_OPTIONS, DatabaseStatusService,
} from '@patrickschop/app-client-angular';
import { AppComponent } from './app';

function setup(get: (path: string) => Promise<unknown>, config: Record<string, unknown> = { title: 'Test title' }) {
  const signOut = vi.fn();
  TestBed.configureTestingModule({
    imports: [AppComponent],
    providers: [
      provideRouter([]),
      { provide: APP_CONFIG, useValue: config },
      { provide: AUTH_CLIENT, useValue: { getAccount: () => ({ name: 'P' }), signOut } },
      { provide: API_CLIENT, useValue: { get } },
      { provide: DATABASE_WAIT_OPTIONS, useValue: { delaysMs: [1], timeoutMs: 20 } },
    ],
  });
  const initialNavigation = vi.spyOn(TestBed.inject(Router), 'initialNavigation').mockImplementation(() => {});
  const fixture = TestBed.createComponent(AppComponent);
  fixture.detectChanges();
  const element = fixture.nativeElement as HTMLElement;
  const settled = async () => {
    await TestBed.inject(DatabaseStatusService).start();
    fixture.detectChanges();
  };
  return { element, fixture, initialNavigation, settled, signOut };
}

const health = (database: string) => async () => ({ status: 'ok', database });

describe('AppComponent', () => {
  it('shows the shell and navigates once when the database answers', async () => {
    const { element, initialNavigation, settled } = setup(health('ok'));
    await settled();

    const links = Array.from(element.querySelectorAll('.nav-link')).map(a => a.getAttribute('href'));
    expect(links).toEqual(['/applications', '/users']);
    expect(element.querySelector('.ps-startup')).toBeNull();
    expect(initialNavigation).toHaveBeenCalledOnce();
  });

  it('shows the startup screen, not the shell, while the database is resuming', () => {
    const { element, initialNavigation } = setup(health('unavailable'));

    expect(element.querySelector('.ps-startup')!.textContent).toContain('The Management service is starting up.');
    expect(element.querySelector('.nav-link')).toBeNull();
    expect(initialNavigation).not.toHaveBeenCalled();
  });

  it('offers to try again when the database stays away, and then opens the shell', async () => {
    let database = 'unavailable';
    const { element, fixture, initialNavigation, settled } = setup(async () => ({ status: 'ok', database }));
    await settled();
    const retry = element.querySelector<HTMLButtonElement>('.ps-startup-retry')!;
    expect(retry.textContent).toContain('Try again');

    database = 'ok';
    retry.click();
    await vi.waitFor(() => {
      fixture.detectChanges();
      expect(element.querySelector('.nav-link')).not.toBeNull();
    });
    expect(initialNavigation).toHaveBeenCalledOnce();
  });

  it('takes the header title from the configuration', async () => {
    const configured = setup(health('ok'));
    await configured.settled();
    expect(configured.element.querySelector('h1')!.textContent).toBe('Test title');

    TestBed.resetTestingModule();
    const fallback = setup(health('ok'), {});
    await fallback.settled();
    expect(fallback.element.querySelector('h1')!.textContent).toBe('Management');
  });

  it('shows the account and signs out', async () => {
    const { element, settled, signOut } = setup(health('ok'));
    await settled();

    expect(element.querySelector('.account-name')!.textContent).toBe('P');
    element.querySelector<HTMLButtonElement>('.sign-out-btn')!.click();
    expect(signOut).toHaveBeenCalled();
  });
});
