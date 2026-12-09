import fs from 'node:fs';
import path from 'node:path';

const rawUrl = (process.env.MHE_API_URL || '').trim().replace(/\/+$/, '').replace(/\/api\/v1$/i, '');
const authEnv = (process.env.MHE_AUTH_REQUIRED || '').trim().toLowerCase();
const authConfig = authEnv === 'true' ? { authRequired: true } : authEnv === 'false' ? { authRequired: false } : {};
const target = path.resolve(process.cwd(), 'public', 'runtime-config.js');
fs.mkdirSync(path.dirname(target), { recursive: true });

const payload = rawUrl
  ? { apiBaseUrl: `${rawUrl}/api/v1`, hubBaseUrl: `${rawUrl}/hubs`, ...authConfig }
  : Object.keys(authConfig).length > 0
    ? authConfig
    : null;

const content = payload
  ? `window.__MHE_DRIVER_CONFIG__ = ${JSON.stringify(payload)};\n`
  : `window.__MHE_DRIVER_CONFIG__ = window.__MHE_DRIVER_CONFIG__ || {};\n`;

fs.writeFileSync(target, content, 'utf8');
console.log(`[driver-portal] runtime-config.js generated (${rawUrl || 'relative defaults'})`);
