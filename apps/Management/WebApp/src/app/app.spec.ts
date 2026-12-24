import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { describe, it, expect, vi } from 'vitest';
import { AppComponent } from './app';
import { API_CLIENT, AUTH_CLIENT } from '@patrickschop/app-client-angular';

async function createApp(get: (path: string) => Promise<unknown>) {
  await TestBed.configureTestingModule({
    imports: [AppComponent],
    providers: [
      provideRouter([]),
      { provide: AUTH_CLIENT, useValue: { getAccount: () => ({ name: 'P' }), signOut: vi.fn() } },
      { provide: API_CLIENT, useValue: { get } }
    ]
  }).compileComponents();

  const fixture = TestBed.createComponent(AppComponent);
  fixture.detectChanges();
  return fixture;
}

describe('AppComponent', () => {
  it('renders the sidebar entries as real links once the database answers', async () => {
    const fixture = await createApp(async () => ({ status: 'ok', database: 'ok' }));
    await fixture.whenStable();
    fixture.detectChanges();

    const hrefs = Array.from<HTMLAnchorElement>(fixture.nativeElement.querySelectorAll('.nav-link'))
      .map(a => a.getAttribute('href'));
    expect(hrefs).toEqual(['/applications', '/users']);
  });

  it('shows the startup message, not the portal, while the database is resuming', async () => {
    const fixture = await createApp(async () => ({ status: 'ok', database: 'unavailable' }));
    // Not whenStable(): the retry timer keeps the zone busy for as long as the database is down.
    await new Promise(resolve => setTimeout(resolve, 50));
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.startup')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.nav-link')).toBeNull();
  });
});
