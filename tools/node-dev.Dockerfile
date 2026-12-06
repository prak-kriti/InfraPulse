# Dev tooling image: Node 24 LTS (Angular 22 supported) + Chromium for headless Karma tests.
FROM node:24-alpine
RUN apk add --no-cache chromium
ENV CHROME_BIN=/usr/bin/chromium-browser NG_CLI_ANALYTICS=false
WORKDIR /repo/frontend
