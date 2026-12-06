# InfraPulse SPA (Angular 22)

Standalone components, zoneless change detection, signals, Bootstrap 5, Leaflet and Chart.js.
See the [root README](../README.md) for running the full stack, and [docs/architecture.md](../docs/architecture.md#frontend) for the design.

```bash
../scripts/node.sh npm ci
../scripts/node.sh npx ng build                 # production build -> dist/frontend/browser
../scripts/node.sh npx ng test --watch=false    # Jasmine + Karma, headless Chromium
```

`ng serve` proxies `/api` to `API_PROXY_TARGET` (default `http://localhost:5080`, see `proxy.conf.js`).
