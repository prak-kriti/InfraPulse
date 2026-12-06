import { Component, inject, signal } from '@angular/core';
import { AbstractControl, FormBuilder, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { toApiError } from '../../core/errors';
import { Alert } from '../../shared/ui';

/** Mirrors the server password policy (the server remains authoritative). */
export function passwordPolicy(control: AbstractControl): ValidationErrors | null {
  const v: string = control.value ?? '';
  const ok = v.length >= 10 && /[a-z]/.test(v) && /[A-Z]/.test(v) && /\d/.test(v);
  return ok ? null : { policy: true };
}

export function matchesField(field: string) {
  return (control: AbstractControl): ValidationErrors | null =>
    control.parent && control.value !== control.parent.get(field)?.value ? { mismatch: true } : null;
}

@Component({
  selector: 'ip-register',
  imports: [ReactiveFormsModule, RouterLink, Alert],
  template: `
    <div class="row justify-content-center">
      <div class="col-sm-10 col-md-8 col-lg-6">
        <div class="card shadow-sm">
          <div class="card-body p-4">
            <h1 class="h3">Create a citizen account</h1>
            <p class="text-body-secondary small">Staff accounts are created by the municipal administrator.</p>
            <ip-alert [message]="error()" />
            <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
              <div class="mb-3">
                <label class="form-label" for="fullName">Full name</label>
                <input id="fullName" class="form-control" formControlName="fullName" autocomplete="name"
                       [class.is-invalid]="invalid('fullName')" />
                <div class="invalid-feedback">Enter your name (2–100 characters).</div>
              </div>
              <div class="mb-3">
                <label class="form-label" for="email">Email</label>
                <input id="email" class="form-control" type="email" formControlName="email" autocomplete="email"
                       [class.is-invalid]="invalid('email')" />
                <div class="invalid-feedback">{{ serverErrors()['email'] ?? 'Enter a valid email address.' }}</div>
              </div>
              <div class="mb-3">
                <label class="form-label" for="phone">Phone (optional)</label>
                <input id="phone" class="form-control" formControlName="phoneNumber" autocomplete="tel" />
              </div>
              <div class="mb-3">
                <label class="form-label" for="password">Password</label>
                <input id="password" class="form-control" type="password" formControlName="password" autocomplete="new-password"
                       [class.is-invalid]="invalid('password')" aria-describedby="pwHelp" />
                <div id="pwHelp" class="form-text">At least 10 characters with upper- and lower-case letters and a digit.</div>
                <div class="invalid-feedback">{{ serverErrors()['password'] ?? 'Password does not meet the policy.' }}</div>
              </div>
              <div class="mb-3">
                <label class="form-label" for="confirm">Confirm password</label>
                <input id="confirm" class="form-control" type="password" formControlName="confirm" autocomplete="new-password"
                       [class.is-invalid]="invalid('confirm')" />
                <div class="invalid-feedback">Passwords do not match.</div>
              </div>
              <button class="btn btn-primary w-100" type="submit" [disabled]="busy()">Create account</button>
            </form>
            <p class="mt-3 small mb-0">Already registered? <a routerLink="/login">Sign in</a></p>
          </div>
        </div>
      </div>
    </div>`,
})
export class RegisterPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly serverErrors = signal<Record<string, string>>({});

  protected readonly form = inject(FormBuilder).nonNullable.group({
    fullName: ['', [Validators.required, Validators.minLength(2), Validators.maxLength(100)]],
    email: ['', [Validators.required, Validators.email]],
    phoneNumber: ['', Validators.maxLength(20)],
    password: ['', [Validators.required, passwordPolicy]],
    confirm: ['', [Validators.required, matchesField('password')]],
  });

  protected invalid(name: keyof typeof this.form.controls): boolean {
    const c = this.form.controls[name];
    return (c.touched && c.invalid) || !!this.serverErrors()[name];
  }

  async submit(): Promise<void> {
    this.form.markAllAsTouched();
    this.form.controls.confirm.updateValueAndValidity();
    if (this.form.invalid) return;
    this.busy.set(true);
    this.error.set(null);
    this.serverErrors.set({});
    try {
      const v = this.form.getRawValue();
      await this.auth.register(v.fullName, v.email, v.password, v.phoneNumber || null);
      await this.router.navigateByUrl('/citizen');
    } catch (e) {
      const err = toApiError(e);
      this.error.set(err.message);
      this.serverErrors.set(Object.fromEntries(Object.entries(err.fieldErrors).map(([k, v]) => [k, v.join(' ')])));
    } finally {
      this.busy.set(false);
    }
  }
}
