import { Component, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { errorMessage } from '../../core/errors';
import { Alert } from '../../shared/ui';
import { matchesField, passwordPolicy } from './register';

@Component({
  selector: 'ip-change-password',
  imports: [ReactiveFormsModule, Alert],
  template: `
    <div class="row justify-content-center">
      <div class="col-sm-10 col-md-7 col-lg-5">
        <div class="card shadow-sm"><div class="card-body p-4">
          <h1 class="h3">Change password</h1>
          @if (auth.user()?.mustChangePassword) {
            <ip-alert kind="warning" message="You are using a temporary password. Choose a new password to continue." />
          }
          <ip-alert [message]="error()" />
          <ip-alert kind="success" [message]="done()" />
          <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
            <div class="mb-3">
              <label class="form-label" for="current">Current password</label>
              <input id="current" class="form-control" type="password" formControlName="currentPassword" autocomplete="current-password" />
            </div>
            <div class="mb-3">
              <label class="form-label" for="new">New password</label>
              <input id="new" class="form-control" type="password" formControlName="newPassword" autocomplete="new-password"
                     [class.is-invalid]="form.controls.newPassword.touched && form.controls.newPassword.invalid" />
              <div class="form-text">At least 10 characters with upper- and lower-case letters and a digit. Other sessions will be signed out.</div>
              <div class="invalid-feedback">Password does not meet the policy.</div>
            </div>
            <div class="mb-3">
              <label class="form-label" for="confirm">Confirm new password</label>
              <input id="confirm" class="form-control" type="password" formControlName="confirm" autocomplete="new-password"
                     [class.is-invalid]="form.controls.confirm.touched && form.controls.confirm.invalid" />
              <div class="invalid-feedback">Passwords do not match.</div>
            </div>
            <button class="btn btn-primary w-100" type="submit" [disabled]="busy()">Change password</button>
          </form>
        </div></div>
      </div>
    </div>`,
})
export class ChangePasswordPage {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly done = signal<string | null>(null);
  protected readonly form = inject(FormBuilder).nonNullable.group({
    currentPassword: ['', Validators.required],
    newPassword: ['', [Validators.required, passwordPolicy]],
    confirm: ['', [Validators.required, matchesField('newPassword')]],
  });

  async submit(): Promise<void> {
    this.form.markAllAsTouched();
    this.form.controls.confirm.updateValueAndValidity();
    if (this.form.invalid) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      const v = this.form.getRawValue();
      const user = await this.auth.changePassword(v.currentPassword, v.newPassword);
      this.form.reset();
      this.done.set('Password changed.');
      await this.router.navigateByUrl(this.auth.homeFor(user.role));
    } catch (e) {
      this.error.set(errorMessage(e));
    } finally {
      this.busy.set(false);
    }
  }
}
