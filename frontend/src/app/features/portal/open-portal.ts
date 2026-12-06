import { HttpClient } from '@angular/common/http';
import { Component, DOCUMENT, inject, input, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/errors';
import { Alert, Spinner } from '../../shared/ui';

/** Only paths inside the Portal are accepted as a return target (no open redirects). */
export function portalTarget(returnUrl: string | null | undefined): string {
  return returnUrl && /^\/portal(\/|$)/.test(returnUrl) && !returnUrl.includes('//') ? returnUrl : '/portal/';
}

/**
 * Single sign-on into the Operations Portal (served by the same nginx at /portal). Gets a single-use, 60-second
 * ticket from the API and posts it to the Portal, which sets its own session cookie — no second password prompt.
 */
@Component({
  selector: 'ip-open-portal',
  imports: [RouterLink, Alert, Spinner],
  template: `
    <h1 class="h4">Operations Portal</h1>
    <ip-alert [message]="error()" />
    @if (error()) {
      <a class="btn btn-outline-primary btn-sm" [routerLink]="auth.homeFor()">Back</a>
    } @else {
      <p class="text-body-secondary">Signing you in to the Operations Portal…</p>
      <ip-spinner />
    }`,
})
export class OpenPortalPage implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly http = inject(HttpClient);
  private readonly document = inject(DOCUMENT);
  readonly returnUrl = input<string>();
  protected readonly error = signal<string | null>(null);

  async ngOnInit(): Promise<void> {
    try {
      const { ticket } = await firstValueFrom(this.http.post<{ ticket: string; expiresAt: string }>('/api/auth/portal-ticket', {}));
      this.post('/portal/Account/Sso', { ticket, returnUrl: portalTarget(this.returnUrl()) });
    } catch (e) {
      this.error.set(errorMessage(e));
    }
  }

  /** A top-level form POST keeps the ticket out of URLs, history and server logs. */
  private post(action: string, fields: Record<string, string>): void {
    const form = this.document.createElement('form');
    form.method = 'POST';
    form.action = action;
    form.hidden = true;
    for (const [name, value] of Object.entries(fields)) {
      const input = this.document.createElement('input');
      input.type = 'hidden';
      input.name = name;
      input.value = value;
      form.appendChild(input);
    }
    this.document.body.appendChild(form);
    form.submit();
  }
}
