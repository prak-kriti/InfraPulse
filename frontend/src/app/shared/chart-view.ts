import { AfterViewInit, Component, DestroyRef, ElementRef, effect, inject, input, viewChild } from '@angular/core';
import { Chart, ChartConfiguration, registerables } from 'chart.js';

Chart.register(...registerables);

/** Thin Chart.js wrapper; re-renders when the configuration input changes. */
@Component({
  selector: 'ip-chart',
  template: `<div class="chart-box" [style.height]="height()"><canvas #canvas role="img" [attr.aria-label]="ariaLabel()"></canvas></div>`,
  styles: `.chart-box { position: relative; width: 100%; }`,
})
export class ChartView implements AfterViewInit {
  readonly config = input.required<ChartConfiguration>();
  readonly height = input('260px');
  readonly ariaLabel = input('Chart');
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private chart: Chart | null = null;
  private ready = false;

  constructor() {
    effect(() => {
      const cfg = this.config();
      if (this.ready) this.draw(cfg);
    });
    inject(DestroyRef).onDestroy(() => this.chart?.destroy());
  }

  ngAfterViewInit(): void {
    this.ready = true;
    this.draw(this.config());
  }

  private draw(cfg: ChartConfiguration): void {
    this.chart?.destroy();
    this.chart = new Chart(this.canvas().nativeElement, {
      ...cfg,
      options: { responsive: true, maintainAspectRatio: false, ...cfg.options },
    });
  }
}
