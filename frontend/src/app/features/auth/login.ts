import { Component, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/errors';
import { Alert } from '../../shared/ui';

@Component({
  selector: 'ip-login',
  imports: [ReactiveFormsModule, RouterLink, Alert],
  template: `
    <div class="row justify-content-center">
      <div class="col-sm-10 col-md-7 col-lg-5">
        <div class="card shadow-sm">
          <div class="card-body p-4">
            <h1 class="h3 mb-1">Sign in</h1>
            <p class="text-body-secondary">Report and track civic issues in your ward.</p>
            @if (expired()) { <ip-alert kind="info" message="Your session expired. Please sign in again." /> }
            <ip-alert [message]="error()" />
            <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
              <div class="mb-3">
                <label class="form-label" for="email">Email</label>
                <input id="email" class="form-control" type="email" formControlName="email" autocomplete="username"
                       [class.is-invalid]="form.controls.email.touched && form.controls.email.invalid" />
                <div class="invalid-feedback">Enter a valid email address.</div>
              </div>
              <div class="mb-3">
                <label class="form-label" for="password">Password</label>
                <input id="password" class="form-control" type="password" formControlName="password" autocomplete="current-password"
                       [class.is-invalid]="form.controls.password.touched && form.controls.password.invalid" />
                <div class="invalid-feedback">Enter your password.</div>
              </div>
              <button class="btn btn-primary w-100" type="submit" [disabled]="busy()">
                @if (busy()) { <span class="spinner-border spinner-border-sm me-1"></span> } Sign in
              </button>
            </form>
            <div class="d-flex justify-content-between mt-3 small">
              <a routerLink="/register">Create a citizen account</a>
              <a routerLink="/forgot-password">Forgot password?</a>
            </div>
          </div>
        </div>
        <details class="mt-3 small text-body-secondary">
          <summary>Demo accounts (synthetic data)</summary>
          <p class="mb-1 mt-2">Password for all demo accounts: <code>Demo-Pass-2026</code></p>
          <ul class="mb-0">
            <li>Citizen: <code>citizen1&#64;infrapulse.example</code></li>
            <li>Officer: <code>officer.roads&#64;infrapulse.example</code></li>
            <li>Field worker: <code>worker.roads1&#64;infrapulse.example</code></li>
          </ul>
        </details>
      </div>
    </div>`,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly returnUrl = input<string>();
  readonly expired = input<string>();

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  async submit(): Promise<void> {
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      const { email, password } = this.form.getRawValue();
      const user = await this.auth.login(email, password);
      const target = user.mustChangePassword ? '/change-password'
        : this.returnUrl()?.startsWith('/') && !this.returnUrl()!.startsWith('//') ? this.returnUrl()! : this.auth.homeFor(user.role);
      await this.router.navigateByUrl(target);
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
