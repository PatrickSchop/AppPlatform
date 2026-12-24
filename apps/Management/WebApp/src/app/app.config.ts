import { ApplicationConfig, provideZoneChangeDetection } from '@angular/core';
import { provideRouter, withDisabledInitialNavigation } from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideAppPlatform, provideTenancy, platformAuthInterceptor } from '@patrickschop/app-client-angular';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideZoneChangeDetection({ eventCoalescing: true }),
    // AppComponent starts navigation once the database answers (it may be paused; see DatabaseAvailabilityService).
    provideRouter(routes, withDisabledInitialNavigation()),
    provideHttpClient(withInterceptors([platformAuthInterceptor as any])),
    provideAppPlatform(),
    provideTenancy(),
  ],
};
