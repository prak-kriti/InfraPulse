import { DecimalPipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ChartConfiguration } from 'chart.js';
import { catchError, of } from 'rxjs';
import { InsightsApi } from '../../core/api.service';
import { errorMessage } from '../../core/errors';
import { Analytics, ComplaintStatus, CountItem } from '../../core/models';
import { ChartView } from '../../shared/chart-view';
import { Alert, STATUS_COLORS, Spinner, humanize } from '../../shared/ui';

const PRIORITY_COLORS: Record<string, string> = { Low: '#6c757d', Medium: '#0dcaf0', High: '#fd7e14', Critical: '#dc3545' };
const SERIES = ['#0d6efd', '#198754'];

function bar(items: CountItem[], label: string, color: string | string[], horizontal = false): ChartConfiguration {
  return {
    type: 'bar',
    data: { labels: items.map(i => humanize(i.label)), datasets: [{ label, data: items.map(i => i.count), backgroundColor: color }] },
    options: {
      indexAxis: horizontal ? 'y' : 'x',
      plugins: { legend: { display: false } },
      scales: { [horizontal ? 'x' : 'y']: { beginAtZero: true, ticks: { precision: 0 } } },
    },
  };
}

@Component({
  selector: 'ip-analytics',
  imports: [DecimalPipe, ChartView, Alert, Spinner],
  template: `
    <ip-alert [message]="error()" />
    @if (data(); as d) {
      <h1 class="h3">Analytics <small class="text-body-secondary fs-6">· {{ d.scope }}</small></h1>
      <div class="row g-3 mb-4">
        <div class="col-6 col-md-3"><div class="card"><div class="card-body"><div class="small text-body-secondary">Total complaints</div><div class="fs-3 fw-semibold">{{ d.total }}</div></div></div></div>
        <div class="col-6 col-md-3"><div class="card"><div class="card-body"><div class="small text-body-secondary">Open</div><div class="fs-3 fw-semibold">{{ d.open }}</div></div></div></div>
        <div class="col-6 col-md-3"><div class="card"><div class="card-body"><div class="small text-body-secondary">Overdue</div><div class="fs-3 fw-semibold" [class.text-danger]="d.overdue > 0">{{ d.overdue }}</div></div></div></div>
        <div class="col-6 col-md-3"><div class="card"><div class="card-body"><div class="small text-body-secondary">Avg. resolution</div>
          <div class="fs-3 fw-semibold">{{ d.averageResolutionHours === null ? '—' : (d.averageResolutionHours | number: '1.0-1') + ' h' }}</div></div></div></div>
      </div>
      <div class="row g-3">
        <div class="col-lg-6"><div class="card"><div class="card-body"><h2 class="h6">By status</h2><ip-chart [config]="charts()!.status" ariaLabel="Complaints by status" /></div></div></div>
        <div class="col-lg-6"><div class="card"><div class="card-body"><h2 class="h6">Submitted vs resolved (6 months)</h2><ip-chart [config]="charts()!.monthly" ariaLabel="Monthly trend" /></div></div></div>
        <div class="col-lg-6"><div class="card"><div class="card-body"><h2 class="h6">By ward</h2><ip-chart [config]="charts()!.ward" ariaLabel="Complaints by ward" /></div></div></div>
        <div class="col-lg-6"><div class="card"><div class="card-body"><h2 class="h6">By category</h2><ip-chart [config]="charts()!.category" ariaLabel="Complaints by category" /></div></div></div>
        <div class="col-lg-6"><div class="card"><div class="card-body"><h2 class="h6">By priority</h2><ip-chart [config]="charts()!.priority" ariaLabel="Complaints by priority" /></div></div></div>
        @if (d.workload) {
          <div class="col-lg-6"><div class="card"><div class="card-body"><h2 class="h6">Field worker workload</h2>
            <table class="table table-sm small mb-0">
              <thead><tr><th>Worker</th><th class="text-end">Active</th><th class="text-end">Completed (30d)</th></tr></thead>
              <tbody>@for (w of d.workload; track w.worker) { <tr><td>{{ w.worker }}</td><td class="text-end">{{ w.active }}</td><td class="text-end">{{ w.completedLast30Days }}</td></tr> }</tbody>
            </table>
          </div></div></div>
        }
      </div>
    } @else if (!error()) { <ip-spinner /> }`,
})
export class AnalyticsPage {
  private readonly api = inject(InsightsApi);
  private errorText: string | null = null;
  protected readonly data = toSignal(this.api.analytics().pipe(catchError(e => { this.errorText = errorMessage(e); return of(null); })));
  protected readonly error = computed(() => (this.data() === null ? this.errorText : null));

  protected readonly charts = computed(() => {
    const d: Analytics | null | undefined = this.data();
    if (!d) return null;
    return {
      status: bar(d.byStatus, 'Complaints', d.byStatus.map(s => STATUS_COLORS[s.label as ComplaintStatus] ?? '#6c757d')),
      ward: bar(d.byWard, 'Complaints', '#0d6efd', true),
      category: bar(d.byCategory, 'Complaints', '#6f42c1', true),
      priority: bar(d.byPriority, 'Complaints', d.byPriority.map(p => PRIORITY_COLORS[p.label] ?? '#6c757d')),
      monthly: {
        type: 'line',
        data: {
          labels: d.monthly.map(m => m.period),
          datasets: [
            { label: 'Submitted', data: d.monthly.map(m => m.submitted), borderColor: SERIES[0], backgroundColor: SERIES[0], tension: 0.2 },
            { label: 'Resolved', data: d.monthly.map(m => m.resolved), borderColor: SERIES[1], backgroundColor: SERIES[1], tension: 0.2 },
          ],
        },
        options: { scales: { y: { beginAtZero: true, ticks: { precision: 0 } } } },
      } satisfies ChartConfiguration,
    };
  });
}
