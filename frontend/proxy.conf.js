// Dev-server proxy: forwards /api to the ASP.NET Core API and /portal to the Operations Portal (same origin as in Compose).
// Override the targets with API_PROXY_TARGET / PORTAL_PROXY_TARGET (e.g. http://infrapulse-api-dev:8080 in Docker).
// The Portal must run with Portal__PathBase=/portal, Portal__WebsiteUrl=/ and Portal__SsoUrl=/open-portal.
const target = process.env.API_PROXY_TARGET || 'http://localhost:5080';
const portal = process.env.PORTAL_PROXY_TARGET || 'http://localhost:5090';
module.exports = {
  '/api': { target, secure: false, changeOrigin: false, logLevel: 'warn' },
  '/portal': { target: portal, secure: false, changeOrigin: false, logLevel: 'warn' },
};
