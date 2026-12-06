import { HttpClient } from '@angular/common/http';
import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { DomSanitizer, SafeUrl } from '@angular/platform-browser';

/**
 * Photos are protected by object-level authorisation, so they cannot be loaded with a plain <img src>
 * (no bearer header). This component fetches the image through HttpClient (interceptor adds the token)
 * and shows it from a revocable object URL.
 */
@Component({
  selector: 'ip-secure-image',
  template: `
    @if (src()) {
      <img [src]="src()" [alt]="alt()" class="img-fluid rounded border secure-img" loading="lazy" />
    } @else if (failed()) {
      <div class="secure-img d-flex align-items-center justify-content-center bg-body-tertiary rounded border small text-body-secondary">Image unavailable</div>
    } @else {
      <div class="secure-img placeholder-glow"><span class="placeholder w-100 h-100 rounded"></span></div>
    }`,
  styles: `.secure-img { width: 100%; height: 160px; object-fit: cover; }`,
})
export class SecureImage {
  private readonly http = inject(HttpClient);
  private readonly sanitizer = inject(DomSanitizer);

  readonly url = input.required<string>();
  readonly alt = input('Complaint photo');
  protected readonly src = signal<SafeUrl | null>(null);
  protected readonly failed = signal(false);
  private objectUrl: string | null = null;

  constructor() {
    effect(onCleanup => {
      const sub = this.http.get(this.url(), { responseType: 'blob' }).subscribe({
        next: blob => {
          this.revoke();
          this.objectUrl = URL.createObjectURL(blob);
          this.src.set(this.sanitizer.bypassSecurityTrustUrl(this.objectUrl));
        },
        error: () => this.failed.set(true),
      });
      onCleanup(() => sub.unsubscribe());
    });
    inject(DestroyRef).onDestroy(() => this.revoke());
  }

  private revoke(): void {
    if (this.objectUrl) URL.revokeObjectURL(this.objectUrl);
    this.objectUrl = null;
  }
}
