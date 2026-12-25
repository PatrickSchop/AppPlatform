import { ApplicationConfig, provideZoneChangeDetection } from '@angular/core';
import { provideRouter, withDisabledInitialNavigation } from '@angular/router';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideAppPlatform, provideTenancy, platformAuthInterceptor } from '@patrickschop/app-client-angular';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideZoneChangeDetection({ eventCoalescing: true }),
    // The first navigation waits for the database (see AppComponent): the route guards query it,
    // and a serverless database may be resuming from a pause.
    provideRouter(routes, withDisabledInitialNavigation()),
    provideHttpClient(withInterceptors([platformAuthInterceptor])),
    provideAppPlatform(),
    provideTenancy(),
  ],
};
