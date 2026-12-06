import { Component, inject, input, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/errors';
import { Alert } from '../../shared/ui';
import { passwordPolicy } from './register';

@Component({
  selector: 'ip-forgot-password',
  imports: [ReactiveFormsModule, RouterLink, Alert],
  template: `
    <div class="row justify-content-center"><div class="col-sm-10 col-md-7 col-lg-5">
      <div class="card shadow-sm"><div class="card-body p-4">
        <h1 class="h3">Forgot password</h1>
        <ip-alert [message]="error()" />
        @if (sent()) {
          <ip-alert kind="success" message="If an account exists for that email, reset instructions have been sent." />
          <p class="small text-body-secondary">This capstone does not send real email; in development the reset link token is written to the API log.</p>
        } @else {
          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <label class="form-label" for="email">Email</label>
            <input id="email" class="form-control mb-3" type="email" formControlName="email" autocomplete="email" />
            <button class="btn btn-primary w-100" type="submit" [disabled]="form.invalid || busy()">Send reset instructions</button>
          </form>
        }
        <p class="mt-3 small mb-0"><a routerLink="/login">Back to sign in</a> · <a routerLink="/reset-password">I have a reset token</a></p>
      </div></div>
    </div></div>`,
})
export class ForgotPasswordPage {
  private readonly auth = inject(AuthService);
  protected readonly busy = signal(false);
  protected readonly sent = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({ email: ['', [Validators.required, Validators.email]] });

  async submit(): Promise<void> {
    this.busy.set(true);
    try {
      await this.auth.forgotPassword(this.form.getRawValue().email);
      this.sent.set(true);
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}

@Component({
  selector: 'ip-reset-password',
  imports: [ReactiveFormsModule, RouterLink, Alert],
  template: `
    <div class="row justify-content-center"><div class="col-sm-10 col-md-7 col-lg-5">
      <div class="card shadow-sm"><div class="card-body p-4">
        <h1 class="h3">Reset password</h1>
        <ip-alert [message]="error()" />
        @if (done()) {
          <ip-alert kind="success" message="Your password has been reset." />
          <a class="btn btn-primary" routerLink="/login">Sign in</a>
        } @else {
          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <label class="form-label" for="email">Email</label>
            <input id="email" class="form-control mb-3" type="email" formControlName="email" />
            <label class="form-label" for="token">Reset token</label>
            <textarea id="token" class="form-control mb-3" rows="3" formControlName="token"></textarea>
            <label class="form-label" for="pw">New password</label>
            <input id="pw" class="form-control mb-1" type="password" formControlName="newPassword" autocomplete="new-password" />
            <div class="form-text mb-3">At least 10 characters with upper- and lower-case letters and a digit.</div>
            <button class="btn btn-primary w-100" type="submit" [disabled]="form.invalid || busy()">Reset password</button>
          </form>
        }
      </div></div>
    </div></div>`,
})
export class ResetPasswordPage {
  private readonly auth = inject(AuthService);
  readonly email = input<string>();
  readonly token = input<string>();
  protected readonly busy = signal(false);
  protected readonly done = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    email: ['', [Validators.required, Validators.email]],
    token: ['', Validators.required],
    newPassword: ['', [Validators.required, passwordPolicy]],
  });

  ngOnInit(): void {
    this.form.patchValue({ email: this.email() ?? '', token: this.token() ?? '' });
  }

  async submit(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const v = this.form.getRawValue();
      await this.auth.resetPassword(v.email, decodeURIComponent(v.token.trim()), v.newPassword);
      this.done.set(true);
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
