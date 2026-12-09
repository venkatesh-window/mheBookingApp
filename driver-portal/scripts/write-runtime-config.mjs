import fs from 'node:fs';
import path from 'node:path';

const rawUrl = (process.env.MHE_API_URL || '').trim().replace(/\/+$/, '').replace(/\/api\/v1$/i, '');
const target = path.resolve(process.cwd(), 'public', 'runtime-config.js');
fs.mkdirSync(path.dirname(target), { recursive: true });

const content = rawUrl
  ? `window.__MHE_DRIVER_CONFIG__ = ${JSON.stringify({ apiBaseUrl: `${rawUrl}/api/v1`, hubBaseUrl: `${rawUrl}/hubs` })};\n`
  : `window.__MHE_DRIVER_CONFIG__ = window.__MHE_DRIVER_CONFIG__ || {};\n`;

fs.writeFileSync(target, content, 'utf8');
console.log(`[driver-portal] runtime-config.js generated (${rawUrl || 'relative defaults'})`);
