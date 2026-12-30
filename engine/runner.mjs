// Runs Lighthouse on a list of pages, in tabs of a Chrome that is already open.
//
//   node runner.mjs <job.json>      run a job
//   node runner.mjs --close <port>  close that Chrome cleanly, so sign-ins are saved
//
// job.json: { port, outDir, name, urls: [], devices: ["desktop","mobile"], runs: 1 }
// Progress goes to stdout, one JSON object per line, each starting with "@@".
// "stop" on stdin (or stdin closing) stops the job and keeps the finished results.

import fs from 'node:fs';
import path from 'node:path';
import readline from 'node:readline';
import puppeteer from 'puppeteer-core';
import lighthouse from 'lighthouse';
import lighthouseLog from 'lighthouse/core/lib/lighthouse-logger.js';
import desktopConfig from 'lighthouse/core/config/desktop-config.js';
import {computeMedianRun} from 'lighthouse/core/lib/median-run.js';
import {buildSummaryHtml, buildSummaryCsv} from './summary.mjs';

const CATEGORIES = ['performance', 'accessibility', 'best-practices', 'seo'];
const LOGIN_URL = /(^|[/._-])(log-?in|sign-?in|sso|auth|oauth2?|authorize|saml2?)([/._?-]|$)/i;

const send = (msg) => process.stdout.write('@@' + JSON.stringify(msg) + '\n');
const log = (text) => send({type: 'log', text});
// Lighthouse reports hundreds of steps; show the few that say where it is.
const STEPS = [
  [/^Benchmarking machine/, 'Measuring the speed of this computer'],
  [/^Navigating to http/, 'Loading the page'],
  [/^Trace Engine total/, 'Measuring performance'],
  [/^Analyzing and running audits/, 'Running the audits'],
  [/^Generating results/, 'Writing the report'],
];
lighthouseLog.events.on('status', ([, text]) => {
  const step = STEPS.find(([pattern]) => pattern.test(text));
  if (step) log('    ' + step[1]);
});
const connect = (port) =>
  puppeteer.connect({browserURL: `http://127.0.0.1:${port}`, defaultViewport: null});

/** Loads the page once to see whether it can be tested. Returns {locked, note}. */
async function checkAccess(page, url) {
  let response;
  try {
    response = await page.goto(url, {waitUntil: 'domcontentloaded', timeout: 60_000});
  } catch (err) {
    if (/timeout/i.test(err.message)) {
      throw new Error('The page did not load within 60 seconds. Chrome may be waiting for a user name and password.');
    }
    if (/ERR_INVALID_AUTH_CREDENTIALS|ERR_HTTP_RESPONSE_CODE_FAILURE/.test(err.message)) {
      return {locked: 'The site asked for a sign-in'};
    }
    throw new Error('The page could not be opened: ' + err.message.split('\n')[0]);
  }
  // Some sites redirect to their sign-in page from script.
  await new Promise((r) => setTimeout(r, 1500));

  const status = response ? response.status() : 0;
  if (status === 401) return {locked: 'The site asked for a sign-in (HTTP 401)'};
  if (status === 403) return {locked: 'The site refused access (HTTP 403)'};
  if (status >= 400) throw new Error(`The page returned HTTP ${status}`);

  const from = new URL(url);
  const to = new URL(page.url());
  const host = (u) => u.hostname.replace(/^www\./, '');
  const moved = host(from) !== host(to) || from.pathname.replace(/\/$/, '') !== to.pathname.replace(/\/$/, '');
  if (moved && LOGIN_URL.test(to.hostname + to.pathname) && !LOGIN_URL.test(from.hostname + from.pathname)) {
    return {locked: `Redirected to a sign-in page (${to.hostname})`};
  }
  const passwordOnly = await page.evaluate(() => {
    const field = [...document.querySelectorAll('input[type=password]')].some((e) => e.getClientRects().length);
    return field && (document.body?.innerText || '').trim().length < 1500;
  }).catch(() => false);
  if (passwordOnly) return {locked: 'The page only shows a password form'};

  return {note: moved ? `Redirected to ${to.href}` : ''};
}

function toResult(lhr) {
  const score = (id) => {
    const s = lhr.categories[id]?.score;
    return typeof s === 'number' ? Math.round(s * 100) : null;
  };
  const metric = (id) => lhr.audits[id]?.numericValue ?? null;
  return {
    performance: score('performance'),
    accessibility: score('accessibility'),
    bestPractices: score('best-practices'),
    seo: score('seo'),
    fcp: metric('first-contentful-paint'),
    lcp: metric('largest-contentful-paint'),
    tbt: metric('total-blocking-time'),
    cls: metric('cumulative-layout-shift'),
    speedIndex: metric('speed-index'),
    finalUrl: lhr.finalDisplayedUrl,
    warnings: lhr.runWarnings,
  };
}

/**
 * Gives every page and device a readable, unique file name without extension:
 * "<folder> Desktop Report", plus the page when the test has more than one.
 */
function reportNames(job) {
  const folder = path.basename(job.outDir);
  const manySites = new Set(job.urls.map((u) => new URL(u).host)).size > 1;
  const used = new Set();
  return job.urls.map((url) => {
    let page = '';
    if (job.urls.length > 1) {
      const u = new URL(url);
      let route = u.pathname;
      try { route = decodeURIComponent(route); } catch { /* Keep it as it is. */ }
      route = route.replace(/[^\p{L}\p{N}]+/gu, ' ').trim().slice(0, 45).trim() || 'home';
      page = manySites ? `${u.hostname.replace(/^www\./, '').slice(0, 30)} ${route}` : route;
      let unique = page;
      for (let n = 2; used.has(unique.toLowerCase()); n++) unique = `${page} ${n}`;
      used.add(unique.toLowerCase());
      page = ` - ${unique}`;
    }
    return {desktop: `${folder} Desktop Report${page}`, mobile: `${folder} Mobile Report${page}`};
  });
}
async function runJob(job) {
  for (const format of ['HTML', 'JSON']) fs.mkdirSync(path.join(job.outDir, format), {recursive: true});
  const names = reportNames(job);

  const started = new Date();
  const results = [];
  let lighthouseVersion = '';
  let stopping = false;
  let page = null;

  const save = () => {
    const info = {name: job.name, started, runs: job.runs, lighthouseVersion, stopped: stopping};
    fs.writeFileSync(path.join(job.outDir, 'summary.html'), buildSummaryHtml(info, results));
    // The BOM makes Excel read the file as UTF-8.
    fs.writeFileSync(path.join(job.outDir, 'summary.csv'), '\ufeff' + buildSummaryCsv(results));
  };

  const stop = () => {
    if (stopping) return;
    stopping = true;
    page?.close().catch(() => {});
  };
  const input = readline.createInterface({input: process.stdin});
  input.on('line', (line) => line.trim() === 'stop' && stop());
  input.on('close', stop);

  const browser = await connect(job.port);
  browser.on('disconnected', stop);

  const record = (row) => {
    results.push(row);
    save();
    log(row.status === 'done'
      ? `  ${row.device}: performance ${row.performance}, accessibility ${row.accessibility}, best practices ${row.bestPractices}, SEO ${row.seo}`
      : `  ${row.device}: ${row.status === 'locked' ? 'needs sign-in' : 'failed'} - ${row.note}`);
    send({type: 'result', ...row});
  };

  for (let index = 0; index < job.urls.length && !stopping; index++) {
    const url = job.urls[index];
    let access;
    log(`Page ${index + 1} of ${job.urls.length}: ${url}`);
    try {
      for (const device of job.devices) send({type: 'status', index, device, text: 'Checking access…'});
      page = await browser.newPage();
      access = await checkAccess(page, url);
    } catch (err) {
      access = {error: err.message};
    } finally {
      await page?.close().catch(() => {});
    }
    if (stopping) break;
    for (const device of job.devices) send({type: 'status', index, device, text: 'Waiting'});

    for (const device of job.devices) {
      if (stopping) break;
      const row = {index, url, device, note: access.note || ''};
      if (access.locked || access.error) {
        record({...row, status: access.locked ? 'locked' : 'error', note: access.locked || access.error});
        continue;
      }
      try {
        const runs = [];
        for (let n = 1; n <= job.runs && !stopping; n++) {
          send({type: 'status', index, device, text: job.runs > 1 ? `Testing (${n} of ${job.runs})…` : 'Testing…'});
          log(`  Testing on ${device}${job.runs > 1 ? ` (run ${n} of ${job.runs})` : ''}`);
          page = await browser.newPage();
          // Chrome slows down tabs that are not in front, which would lower the score.
          await page.bringToFront();
          try {
            const run = await lighthouse(url, {
              output: ['html', 'json'],
              logLevel: 'silent',
              onlyCategories: CATEGORIES,
            }, device === 'desktop' ? desktopConfig : undefined, page);
            if (run.lhr.runtimeError) throw new Error(run.lhr.runtimeError.message);
            runs.push(run);
          } finally {
            await page.close().catch(() => {});
          }
        }
        if (stopping) break;

        const lhr = runs.length > 1 ? computeMedianRun(runs.map((r) => r.lhr)) : runs[0].lhr;
        const chosen = runs.find((r) => r.lhr === lhr);
        lighthouseVersion = lhr.lighthouseVersion;
        const base = names[index][device];
        fs.writeFileSync(path.join(job.outDir, 'HTML', base + '.html'), chosen.report[0]);
        fs.writeFileSync(path.join(job.outDir, 'JSON', base + '.json'), chosen.report[1]);
        record({...row, status: 'done', report: `HTML/${base}.html`, ...toResult(lhr)});
      } catch (err) {
        if (stopping) break;
        record({...row, status: 'error', note: err.message.split('\n')[0]});
      }
    }
  }

  save();
  send({type: 'finished', stopped: stopping});
  await browser.disconnect().catch(() => {});
}

try {
  if (process.argv[2] === '--close') {
    const browser = await connect(process.argv[3]);
    await browser.close();
  } else {
    await runJob(JSON.parse(fs.readFileSync(process.argv[2], 'utf8')));
  }
  process.exit(0);
} catch (err) {
  send({type: 'fatal', text: err.message});
  process.exit(1);
}
