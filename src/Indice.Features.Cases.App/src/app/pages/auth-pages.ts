import { Component, OnInit, inject } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '@indice/ng-auth';
import { LucideArrowRight } from '@lucide/angular';
import { TranslatePipe, TranslateService } from '@ngx-translate/core';
import { LogoComponent } from '../ui/logo/logo.component';
import { SplashComponent } from './splash.component';

/** Entry point: sends signed-in users to the dashboard, everyone else to the identity provider. */
@Component({
  selector: 'app-home',
  imports: [SplashComponent],
  template: `<app-splash message="home.signingIn" />`
})
export class HomeComponent implements OnInit {
  private readonly _auth = inject(AuthService);
  private readonly _router = inject(Router);

  public ngOnInit(): void {
    this._auth.isLoggedIn().subscribe(isLoggedIn => {
      if (isLoggedIn) {
        this._router.navigate(['/dashboard']);
      } else {
        this._auth.signinRedirect({ location: '/dashboard' });
      }
    });
  }
}

@Component({
  selector: 'app-auth-callback',
  imports: [SplashComponent],
  template: `<app-splash message="home.signingIn" />`
})
export class AuthCallbackComponent implements OnInit {
  private readonly _auth = inject(AuthService);
  private readonly _router = inject(Router);

  public ngOnInit(): void {
    this._auth.signinRedirectCallback().subscribe(user => {
      if (user) {
        this._router.navigateByUrl((user.url_state as string | undefined) || '/');
      }
    });
  }
}

@Component({
  selector: 'app-auth-renew',
  template: ``
})
export class AuthRenewComponent implements OnInit {
  private readonly _auth = inject(AuthService);
  private readonly _router = inject(Router);

  public ngOnInit(): void {
    this._auth.signinSilentCallback().subscribe(user => {
      if (!user) {
        this._router.navigate(['/forbidden']);
      }
    });
  }
}

@Component({
  selector: 'app-logout',
  imports: [SplashComponent],
  template: `<app-splash message="home.signingOut" />`
})
export class LogoutComponent implements OnInit {
  private readonly _auth = inject(AuthService);

  public ngOnInit(): void {
    this._auth.signoutRedirect();
  }
}

@Component({
  selector: 'app-logged-out',
  imports: [RouterLink, TranslatePipe, LogoComponent, LucideArrowRight],
  host: { class: 'grid min-h-dvh place-items-center bg-base-200 px-6' },
  template: `
    <div class="flex w-full max-w-md flex-col items-center gap-8 text-center">
      <app-logo [size]="56" ring="var(--color-base-200)" />
      @if (translate.isLoading()) {
        <span class="loading loading-dots loading-sm text-primary" aria-hidden="true"></span>
      } @else {
        <div class="space-y-3">
          <h1 class="text-3xl font-semibold tracking-tight text-balance sm:text-4xl">{{ 'loggedOut.title' | translate }}</h1>
          <p class="text-base-content/70">{{ 'loggedOut.message' | translate }}</p>
        </div>
        <a routerLink="/home" class="btn btn-primary btn-wide gap-2">
          {{ 'loggedOut.signIn' | translate }}<svg lucideArrowRight class="size-4" aria-hidden="true"></svg>
        </a>
      }
    </div>
  `
})
export class LoggedOutComponent {
  protected readonly translate = inject(TranslateService);
}
