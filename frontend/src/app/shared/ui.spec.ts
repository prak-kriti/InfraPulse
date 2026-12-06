import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ComplaintStatus } from '../core/models';
import { StatusBadge, humanize, priorityClass, statusClass } from './ui';

@Component({ imports: [StatusBadge], template: `<ip-status-badge [status]="status()" />` })
class Host { readonly status = signal<ComplaintStatus>('PendingReview'); }

describe('UI helpers', () => {
  it('humanizes enum values', () => {
    expect(humanize('PendingReview')).toBe('Pending review');
    expect(humanize('FieldWorker')).toBe('Field worker');
    expect(humanize(null)).toBe('');
  });

  it('gives every status and priority a badge class', () => {
    for (const s of ['Submitted', 'Verified', 'Rejected', 'Assigned', 'InProgress', 'PendingReview', 'Resolved', 'Reopened'] as const) {
      expect(statusClass(s)).toMatch(/^text-bg-/);
    }
    expect(priorityClass('Critical')).toContain('danger');
  });

  it('StatusBadge renders a readable label and updates with its input', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const el: HTMLElement = fixture.nativeElement;
    expect(el.textContent?.trim()).toBe('Pending review');
    fixture.componentInstance.status.set('Resolved');
    await fixture.whenStable();
    expect(el.textContent?.trim()).toBe('Resolved');
    expect(el.querySelector('.badge')?.className).toContain('text-bg-');
  });
});
