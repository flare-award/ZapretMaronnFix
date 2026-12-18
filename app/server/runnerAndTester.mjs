import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import net from 'node:net';
import { spawn, execFile } from 'node:child_process';
import { promisify } from 'node:util';
import {
  loadSettings,
  saveSettings,
  ensureUserListsExist,
  parseBatWinwsArgs,
  readGameFilter,
  readIpsetFilter,
  readStrategies,
  parseTargetsFile,
  readTestHistory,
  computeStrategyMetrics,
  REPO_ROOT,
  appendEventLog,
} from './zapretAdapter.mjs';

const execFileAsync = promisify(execFile);
const isWin = os.platform() === 'win32';

let activeChild = null;
let activeProcessMonitor = null;
let stoppingIntentionally = false;
let crashTimestamps = [];
let runtimeChangeListener = null;

let runtimeState = {
  running: false,
  activeStrategy: null,
  startedAt: null,
  pid: null,
  appliedGameFilter: 'disabled',
  appliedIpsetMode: 'none',
  expandedCommand: null,
  autoRestartsCount: 0,
  lastRecoveryAt: null,
  lastExitReason: null,
  modeNote: isWin ? null : 'Режим предпросмотра (на Windows запускает нативный bin/winws2.exe или bin/winws.exe)',
};

let testJob = {
  running: false,
  aborted: false,
  mode: 'standard',
  phaseLabel: null,
  startedAt: null,
  finishedAt: null,
  currentStrategy: null,
  completedCount: 0,
  totalCount: 0,
  progressPct: 0,
  results: [],
  savedFileName: null,
  error: null,
};

export function setRuntimeChangeListener(listener) {
  runtimeChangeListener = typeof listener === 'function' ? listener : null;
}

function notifyRuntimeChanged() {
  if (runtimeChangeListener) {
    try {
      runtimeChangeListener();
    } catch {
      // ignore
    }
  }
}

export function getRuntimeState() {
  return { ...runtimeState };
}

export function getTestJobState() {
  return { ...testJob };
}

async function killExistingWinwsProcessesOnWindows() {
  if (!isWin) return;
  for (const executable of ['winws2.exe', 'winws.exe']) {
    try {
      await execFileAsync('taskkill', ['/IM', executable, '/F']);
    } catch {
      // ignore if not running
    }
  }
}

async function unloadWinDivertDriverIfIdle() {
  if (!isWin) return;
  for (const drv of ['WinDivert', 'WinDivert14', 'WinDivert64']) {
    try {
      await execFileAsync('sc.exe', ['stop', drv]);
    } catch {
      // ignore
    }
    try {
      await execFileAsync('sc.exe', ['delete', drv]);
    } catch {
      // ignore
    }
  }
}

export async function shutdownBypassServicesAndDriver() {
  if (activeProcessMonitor) {
    clearInterval(activeProcessMonitor);
    activeProcessMonitor = null;
  }
  if (activeChild) {
    try {
      activeChild.removeAllListeners('exit');
      activeChild.kill('SIGTERM');
    } catch {
      // ignore
    }
    activeChild = null;
  }

  runtimeState = {
    ...runtimeState,
    running: false,
    activeStrategy: null,
    startedAt: null,
    pid: null,
    expandedCommand: null,
  };

  if (!isWin) {
    return { ok: true };
  }

  for (const svc of ['zapret', 'GoodbyeDPI', 'discordfix_zapret', 'winws1', 'winws2']) {
    try {
      await execFileAsync('sc.exe', ['stop', svc]);
    } catch {
      // ignore
    }
    try {
      await execFileAsync('net', ['stop', svc]);
    } catch {
      // ignore
    }
  }

  for (const procName of ['winws2.exe', 'winws.exe', 'goodbyedpi.exe']) {
    try {
      await execFileAsync('taskkill', ['/IM', procName, '/F']);
    } catch {
      // ignore
    }
  }

  await new Promise((r) => setTimeout(r, 180));
  await unloadWinDivertDriverIfIdle();

  return { ok: true };
}

async function enableTcpTimestampsOnWindows() {
  if (!isWin) return;
  try {
    await execFileAsync('netsh', ['interface', 'tcp', 'set', 'global', 'timestamps=enabled']);
  } catch {
    // ignore if lacking elevation
  }
}

export async function enableTcpTimestampsAction() {
  if (!isWin) {
    return { ok: true, message: 'В среде Windows включает TCP Timestamps через netsh' };
  }
  await enableTcpTimestampsOnWindows();
  return { ok: true, message: 'Глобальные TCP Timestamps включены' };
}

export async function stopStrategyProcess(options = {}) {
  const strategyWasRunning = runtimeState.running ? runtimeState.activeStrategy : null;
  stoppingIntentionally = true;
  if (activeProcessMonitor) {
    clearInterval(activeProcessMonitor);
    activeProcessMonitor = null;
  }
  if (activeChild) {
    try {
      activeChild.removeAllListeners('exit');
      activeChild.removeAllListeners('error');
      activeChild.kill('SIGTERM');
    } catch {
      // ignore
    }
    activeChild = null;
  }
  await killExistingWinwsProcessesOnWindows();
  if (!options.keepDriver) {
    await unloadWinDivertDriverIfIdle();
  }
  runtimeState = {
    ...runtimeState,
    running: false,
    activeStrategy: null,
    startedAt: null,
    pid: null,
    expandedCommand: null,
  };
  stoppingIntentionally = false;
  if (strategyWasRunning && !testJob.running) appendEventLog('strategy', 'Стратегия остановлена', { strategy: strategyWasRunning });
  return getRuntimeState();
}

function scheduleCrashAutoRecovery(crashedStrategy) {
  if (stoppingIntentionally || testJob.running) return;
  const settings = loadSettings();
  if (!settings.autoRestartOnCrash) {
    runtimeState.lastExitReason = 'Процесс winws завершился';
    notifyRuntimeChanged();
    return;
  }

  const now = Date.now();
  crashTimestamps = crashTimestamps.filter((ts) => now - ts < 60000);
  crashTimestamps.push(now);

  if (crashTimestamps.length > 3) {
    runtimeState.lastExitReason = 'Автоперезапуск приостановлен (3 сбоя подряд за минуту)';
    notifyRuntimeChanged();
    return;
  }

  runtimeState.lastExitReason = 'Перезапуск после сбоя winws...';
  notifyRuntimeChanged();

  setTimeout(async () => {
    if (stoppingIntentionally || testJob.running || runtimeState.running) return;
    try {
      await startStrategyProcess(crashedStrategy, { isAutoRecovery: true });
      runtimeState.autoRestartsCount = (runtimeState.autoRestartsCount || 0) + 1;
      runtimeState.lastRecoveryAt = Date.now();
      runtimeState.lastExitReason = null;
      notifyRuntimeChanged();
    } catch {
      runtimeState.lastExitReason = 'Не удалось перезапустить winws.exe автоматически';
      notifyRuntimeChanged();
    }
  }, 1200);
}

export async function startStrategyProcess(strategyFileOverride, options = {}) {
  if (testJob.running) {
    throw new Error('Дождитесь завершения тестирования стратегий или остановите тест');
  }
  const settings = loadSettings();
  const zapretDir = settings.zapretDir;
  let strategyFile = strategyFileOverride || settings.selectedStrategy;
  const compatibleStrategies = readStrategies(zapretDir, settings.packetEngine);
  if (!compatibleStrategies.some((item) => item.fileName === strategyFile)) {
    const fallback = compatibleStrategies.find((item) => item.fileName === 'general (ALT11).bat') || compatibleStrategies[0];
    if (!fallback) throw new Error('Для выбранного движка не найдено совместимых стратегий');
    strategyFile = fallback.fileName;
    if (!options.preserveSelectedStrategy) saveSettings({ selectedStrategy: strategyFile });
  }

  ensureUserListsExist(zapretDir);
  const parsed = parseBatWinwsArgs(zapretDir, strategyFile, settings.packetEngine);
  const ipset = readIpsetFilter(zapretDir);

  await stopStrategyProcess({ keepDriver: Boolean(options.keepDriver) });

  if (!options.isAutoRecovery) {
    crashTimestamps = [];
  }

  if (
    strategyFileOverride &&
    strategyFileOverride !== settings.selectedStrategy &&
    !options.preserveSelectedStrategy
  ) {
    saveSettings({ selectedStrategy: strategyFileOverride });
  }

  if (isWin) {
    if (!fs.existsSync(parsed.winwsPath)) {
      throw new Error(`Не найден исполняемый файл ${parsed.winwsPath}`);
    }
    await enableTcpTimestampsOnWindows();
    // Current upstream winws2 strategies are executed as their original BAT
    // files. Archived winws strategies live in a compatibility subfolder
    // without their own service.bat/bin tree, so that legacy engine keeps the
    // direct compatibility launcher.
    if (settings.packetEngine === 'winws') {
      const child = spawn(parsed.winwsPath, parsed.args, {
        cwd: parsed.cwd,
        windowsHide: !settings.showWinwsConsole,
        detached: true,
        stdio: 'ignore',
      });
      activeChild = child;
      await new Promise((resolve, reject) => {
        const timer = setTimeout(resolve, 650);
        child.once('error', (error) => { clearTimeout(timer); reject(error); });
        child.once('exit', () => { clearTimeout(timer); reject(new Error('winws.exe завершился сразу после запуска')); });
      });
      child.on('exit', () => {
        if (activeChild === child) {
          activeChild = null;
          runtimeState.running = false;
          runtimeState.pid = null;
          runtimeState.startedAt = null;
          scheduleCrashAutoRecovery(strategyFile);
          notifyRuntimeChanged();
        }
      });
    } else {
      // service.bat remains the sole authority for all filter state and CMD expansion.
      await launchStrategyBat(
        zapretDir,
        strategyFile,
        settings.packetEngine,
        !settings.showWinwsConsole
      );
      if (!(await waitForWindowsProcess(parsed.executableName))) {
        throw new Error(`${parsed.executableName} не запустился через ${strategyFile}`);
      }
    }

    runtimeState = {
      ...runtimeState,
      running: true,
      activeStrategy: strategyFile,
      startedAt: Date.now(),
      pid: activeChild?.pid || null,
      appliedGameFilter: parsed.appliedGameFilter,
      appliedIpsetMode: ipset.mode,
      expandedCommand: settings.packetEngine === 'winws'
        ? parsed.expandedPreview
        : `cmd.exe /d /s /c call "${path.join(zapretDir, strategyFile)}"`,
      lastExitReason: null,
      modeNote: null,
    };
    if (settings.packetEngine !== 'winws') {
      activeProcessMonitor = setInterval(async () => {
        if (!runtimeState.running || !(await isWindowsProcessRunning(parsed.executableName))) {
          if (activeProcessMonitor) clearInterval(activeProcessMonitor);
          activeProcessMonitor = null;
          if (runtimeState.running) {
            runtimeState.running = false;
            runtimeState.pid = null;
            runtimeState.startedAt = null;
            scheduleCrashAutoRecovery(strategyFile);
            notifyRuntimeChanged();
          }
        }
      }, 1500);
      activeProcessMonitor.unref?.();
    }
  } else {
    // Non-Windows preview sandbox: hold lightweight session state without WinDivert driver
    runtimeState = {
      ...runtimeState,
      running: true,
      activeStrategy: strategyFile,
      startedAt: Date.now(),
      pid: process.pid,
      appliedGameFilter: parsed.appliedGameFilter,
      appliedIpsetMode: ipset.mode,
      expandedCommand: parsed.expandedPreview,
      lastExitReason: null,
      modeNote: 'Предпросмотр в Linux: на Windows запускается прямой процесс winws без установки службы',
    };
  }

  if (!options.preserveSelectedStrategy && !testJob.running) {
    appendEventLog('strategy', 'Стратегия запущена', { strategy: strategyFile, executable: parsed.executableName });
  }
  return getRuntimeState();
}

export async function restartIfRunning() {
  if (!runtimeState.running) {
    return getRuntimeState();
  }
  const settings = loadSettings();
  const nextStrat = settings.selectedStrategy || runtimeState.activeStrategy;
  if (!nextStrat) {
    return getRuntimeState();
  }
  return startStrategyProcess(nextStrat);
}

export async function applyWindowsStartupSetting(enabled, startMinimized = false) {
  if (!isWin) return { applied: true, note: 'Настройка сохранена (применяется в реестре/планировщике на Windows)' };

  const taskName = 'ZapretControlAutoStart';
  const launcherExe = path.join(REPO_ROOT, 'ZapretControl.exe');
  const launcherBat = path.join(REPO_ROOT, 'ZapretControl.bat');
  const targetCmd = fs.existsSync(launcherExe)
    ? `"${launcherExe}"${startMinimized ? ' --minimized' : ''}`
    : `"${launcherBat}"${startMinimized ? ' --minimized' : ''}`;

  if (enabled) {
    try {
      await execFileAsync('schtasks', [
        '/Create',
        '/TN',
        taskName,
        '/TR',
        targetCmd,
        '/SC',
        'ONLOGON',
        '/RL',
        'HIGHEST',
        '/F',
      ]);
      return { applied: true, method: 'schtasks' };
    } catch {
      // Fallback to HKCU Run if process wasn't elevated
      await execFileAsync('reg', [
        'add',
        'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run',
        '/v',
        taskName,
        '/t',
        'REG_SZ',
        '/d',
        targetCmd,
        '/f',
      ]);
      return { applied: true, method: 'registry' };
    }
  } else {
    try {
      await execFileAsync('schtasks', ['/Delete', '/TN', taskName, '/F']);
    } catch {
      // ignore
    }
    try {
      await execFileAsync('reg', [
        'delete',
        'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run',
        '/v',
        taskName,
        '/f',
      ]);
    } catch {
      // ignore
    }
    return { applied: true, method: 'removed' };
  }
}

export async function fixWinDivertConflictsOnWindows() {
  if (!isWin) {
    return { ok: true, actions: ['В среде Windows останавливает конфликтующие службы zapret, GoodbyeDPI и освобождает драйвер WinDivert'] };
  }
  const actions = [];
  for (const svc of ['zapret', 'GoodbyeDPI', 'discordfix_zapret', 'winws1', 'winws2', 'WinDivert', 'WinDivert14']) {
    try {
      await execFileAsync('net', ['stop', svc]);
      actions.push(`Остановлена служба ${svc}`);
    } catch {
      // ignore
    }
    try {
      await execFileAsync('sc.exe', ['delete', svc]);
      actions.push(`Удалена автозапускаемая служба ${svc}`);
    } catch {
      // ignore
    }
  }
  await killExistingWinwsProcessesOnWindows();
  if (actions.length === 0) {
    actions.push('Конфликтующих служб и зависших драйверов WinDivert не обнаружено');
  }
  return { ok: true, actions };
}

export async function clearDiscordCacheOnWindows() {
  if (!isWin) {
    return { ok: true, cleared: ['В среде Windows очищает Cache, Code Cache и GPUCache в %APPDATA%\\discord (Stable, PTB, Canary)'] };
  }
  const appData = process.env.APPDATA;
  if (!appData) throw new Error('Переменная APPDATA не найдена');

  const variants = [
    ['Discord.exe', 'Discord Stable', path.join(appData, 'discord')],
    ['DiscordPTB.exe', 'Discord PTB', path.join(appData, 'discordptb')],
    ['DiscordCanary.exe', 'Discord Canary', path.join(appData, 'discordcanary')],
    ['DiscordDevelopment.exe', 'Discord Dev', path.join(appData, 'discorddevelopment')],
  ];
  const cleared = [];
  for (const [procName, label, dir] of variants) {
    if (!fs.existsSync(dir)) continue;
    try {
      await execFileAsync('taskkill', ['/IM', procName, '/F']);
    } catch {
      // ignore
    }
    for (const sub of ['Cache', 'Code Cache', 'GPUCache']) {
      const subPath = path.join(dir, sub);
      if (fs.existsSync(subPath)) {
        fs.rmSync(subPath, { recursive: true, force: true });
        cleared.push(`${label}: очищен ${sub}`);
      }
    }
  }
  if (cleared.length === 0) {
    cleared.push('Кэш-папки Discord уже пусты или клиент не установлен в %APPDATA%');
  }
  return { ok: true, cleared };
}

function measureTcpConnectMs(host, port = 443, timeoutMs = 2500) {
  return new Promise((resolve) => {
    const start = performance.now();
    const sock = net.createConnection({ host, port });
    let done = false;
    const finish = (val) => {
      if (done) return;
      done = true;
      sock.destroy();
      resolve(val);
    };
    sock.setTimeout(timeoutMs);
    sock.on('connect', () => finish(Math.max(1, Math.round(performance.now() - start))));
    sock.on('timeout', () => finish(null));
    sock.on('error', () => finish(null));
  });
}

async function checkSingleTargetWindows(target, timeoutSec = 4) {
  if (target.isPingOnly) {
    try {
      const { stdout } = await execFileAsync('ping', ['-n', '1', '-w', '2000', target.pingHost]);
      const m = stdout.match(/[=<](\d+)\s*(?:ms|мс)/i);
      return {
        id: target.id,
        category: target.category,
        isPingOnly: true,
        http: 'NA',
        tls12: 'NA',
        tls13: 'NA',
        pingMs: m ? parseInt(m[1], 10) : null,
      };
    } catch {
      return { id: target.id, category: target.category, isPingOnly: true, http: 'NA', tls12: 'NA', tls13: 'NA', pingMs: null };
    }
  }

  const runCurl = async (extraArgs) => {
    try {
      await execFileAsync('curl.exe', [
        '-q',
        '--noproxy',
        '*',
        '-I',
        '-s',
        '-m',
        String(timeoutSec),
        '--connect-timeout',
        '2',
        '-o',
        'NUL',
        '--show-error',
        ...extraArgs,
        target.value,
      ]);
      return 'OK';
    } catch (err) {
      const code = err && typeof err.code === 'number' ? err.code : 1;
      const stderr = String((err && err.stderr) || '');
      if (code === 35 || /not supported|unsupported|schannel/i.test(stderr)) return 'UNSUP';
      return 'ERROR';
    }
  };

  // Match the original Flowseal tester: protocol checks for one target are
  // sequential. Launching every HTTP/TLS probe simultaneously made mobile and
  // otherwise high-latency links report entire strategies as failed.
  const tcpPingPromise = measureTcpConnectMs(target.pingHost, 443, 2200);
  const http = await runCurl(['--http1.1']);
  const tls12 = await runCurl(['--tlsv1.2', '--tls-max', '1.2']);
  const tls13 = await runCurl(['--tlsv1.3', '--tls-max', '1.3']);
  const tcpPing = await tcpPingPromise;

  return {
    id: target.id,
    category: target.category,
    isPingOnly: false,
    http,
    tls12,
    tls13,
    pingMs: tcpPing,
  };
}

function formatReportTimestamp(d = new Date()) {
  const pad = (n) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}_${pad(d.getHours())}-${pad(d.getMinutes())}-${pad(d.getSeconds())}`;
}

function serializeTestReport(strategiesResults, reportType = 'standard') {
  const lines = [];
  for (const s of strategiesResults) {
    lines.push(`Config: ${s.fileName} (Type: ${s.testType || reportType})`);
    for (const t of s.targets) {
      const pingStr = t.pingMs !== null ? `${t.pingMs} ms` : 'n/a';
      if (t.isPingOnly) {
        lines.push(`  ${t.id} :  | Ping: ${pingStr}`);
      } else {
        lines.push(`  ${t.id} : HTTP:${t.http.padEnd(5)} TLS1.2:${t.tls12.padEnd(5)} TLS1.3:${t.tls13.padEnd(5)} | Ping: ${pingStr}`);
      }
    }
    lines.push('');
  }
  lines.push('=== ANALYTICS ===');
  for (const s of strategiesResults) {
    lines.push(`${s.fileName} : OK ${s.passedChecks}/${s.totalChecks} (${s.overallScore}%), Avg Ping: ${s.avgPingMs ?? 'n/a'} ms`);
  }
  return lines.join('\r\n') + '\r\n';
}

// Live quick availability probe without stopping active winws (#1)
export async function runQuickLiveProbe() {
  const settings = loadSettings();
  const zapretDir = settings.zapretDir;
  const allTargets = parseTargetsFile(zapretDir).filter((t) => !t.isPingOnly && t.category !== 'dns');

  // Pick one primary representative target per service category (skipping duplicate Google if YouTube exists)
  const pickedByCat = new Map();
  for (const t of allTargets) {
    if (t.category === 'google') continue;
    if (!pickedByCat.has(t.category)) {
      pickedByCat.set(t.category, t);
    }
  }
  const chosen = Array.from(pickedByCat.values()).slice(0, 6);

  if (isWin) {
    const rawResults = await Promise.all(chosen.map((t) => checkSingleTargetWindows(t, 3)));
    const items = chosen.map((t, idx) => {
      const r = rawResults[idx];
      const ok = r.http === 'OK' && r.tls12 === 'OK';
      return {
        category: t.category,
        label: t.categoryLabel || t.category,
        shortLabel: t.categoryShortLabel || t.categoryLabel || t.category,
        targetId: t.id,
        ok,
        pingMs: r.pingMs,
      };
    });
    return {
      checkedAt: new Date().toISOString(),
      bypassRunning: runtimeState.running,
      activeStrategy: runtimeState.activeStrategy,
      items,
    };
  }

  // Non-Windows preview sandbox: real TCP latency to GitHub + realistic status based on active strategy
  const liveGhPing = (await measureTcpConnectMs('github.com', 443, 1800)) || 44;
  const { latestRun } = readTestHistory(zapretDir);
  const activeStratName = runtimeState.running ? runtimeState.activeStrategy : null;
  const histStrat =
    activeStratName && latestRun
      ? latestRun.strategies.find((s) => s.fileName.toLowerCase() === activeStratName.toLowerCase())
      : null;

  const items = chosen.map((t) => {
    const jitter = Math.floor((Math.random() - 0.5) * 4);
    if (t.category === 'github') {
      return {
        category: t.category,
        label: t.categoryLabel || 'GitHub',
        shortLabel: t.categoryShortLabel || 'GH',
        targetId: t.id,
        ok: true,
        pingMs: Math.max(14, liveGhPing + jitter),
      };
    }
    if (!runtimeState.running) {
      const unblockedCats = new Set(['cloudflare']);
      const ok = unblockedCats.has(t.category);
      return {
        category: t.category,
        label: t.categoryLabel || t.category,
        shortLabel: t.categoryShortLabel || t.category,
        targetId: t.id,
        ok,
        pingMs: ok ? 34 + jitter : null,
      };
    }
    const prev = histStrat ? histStrat.targets.find((pt) => pt.id.toLowerCase() === t.id.toLowerCase()) : null;
    const isAltFixed = activeStratName === 'general (ALT11).bat' || activeStratName === 'general (ALT13).bat' || /^custom\s*-/i.test(activeStratName || '');
    const ok = isAltFixed ? true : prev ? prev.http === 'OK' && prev.tls12 === 'OK' : true;
    const basePing = prev && prev.pingMs ? prev.pingMs : t.category === 'youtube' ? 64 : 33;
    return {
      category: t.category,
      label: t.categoryLabel || t.category,
      shortLabel: t.categoryShortLabel || t.category,
      targetId: t.id,
      ok,
      pingMs: ok ? Math.max(12, basePing + jitter) : null,
    };
  });

  return {
    checkedAt: new Date().toISOString(),
    bypassRunning: runtimeState.running,
    activeStrategy: runtimeState.activeStrategy,
    items,
  };
}

async function mapWithConcurrency(items, concurrency, worker) {
  const results = new Array(items.length);
  let nextIndex = 0;
  const runners = Array.from({ length: Math.min(Math.max(1, concurrency), items.length) }, async () => {
    while (true) {
      const index = nextIndex++;
      if (index >= items.length) return;
      results[index] = await worker(items[index], index);
    }
  });
  await Promise.all(runners);
  return results;
}

async function isWindowsProcessRunning(imageName) {
  try {
    const { stdout } = await execFileAsync(
      'tasklist.exe',
      ['/FI', `IMAGENAME eq ${imageName}`, '/FO', 'CSV', '/NH'],
      { windowsHide: true, timeout: 3000 }
    );
    return String(stdout || '').toLowerCase().includes(`"${imageName.toLowerCase()}"`);
  } catch {
    return false;
  }
}

async function waitForWindowsProcess(imageName, timeoutMs = 5000) {
  const startedAt = Date.now();
  while (Date.now() - startedAt < timeoutMs) {
    if (await isWindowsProcessRunning(imageName)) return true;
    await new Promise((resolve) => setTimeout(resolve, 200));
  }
  return false;
}

async function launchStrategyBat(
  zapretDir,
  strategyFile,
  packetEngine = 'winws2',
  hideWinwsConsole = true
) {
  const strategyDir = packetEngine === 'winws' ? path.join(zapretDir, 'legacy') : zapretDir;
  const sourceBatPath = path.join(strategyDir, strategyFile);
  if (!fs.existsSync(sourceBatPath)) throw new Error(`Стратегия не найдена: ${strategyFile}`);

  let batPath = sourceBatPath;
  let temporaryBatPath = null;
  if (hideWinwsConsole && packetEngine !== 'winws') {
    // Upstream BATs use START /MIN, which intentionally creates a visible
    // console window. Keep the BAT and all service.bat expansion unchanged,
    // but use START /B so winws2 stays attached to our hidden CMD console.
    const source = fs.readFileSync(sourceBatPath, 'utf8');
    const hidden = source.replace(
      /^(start\s+"zapret:[^"\r\n]*"\s+)\/min(?=\s+"?%BIN%winws2\.exe"?)/im,
      '$1/b'
    );
    if (hidden === source) {
      throw new Error(`${strategyFile}: не найдена штатная команда запуска winws2`);
    }
    for (const staleName of fs.readdirSync(strategyDir)) {
      if (!/^service\.zapret-control-launch-\d+-\d+\.bat$/i.test(staleName)) continue;
      try { fs.unlinkSync(path.join(strategyDir, staleName)); } catch { /* best effort */ }
    }
    temporaryBatPath = path.join(
      strategyDir,
      `service.zapret-control-launch-${process.pid}-${Date.now()}.bat`
    );
    fs.writeFileSync(temporaryBatPath, hidden, 'utf8');
    batPath = temporaryBatPath;
  }
  if (batPath.includes('"')) throw new Error('Путь к стратегии содержит недопустимую кавычку');

  // cmd.exe applies its own unusual /S /C quote stripping. Pass the canonical
  // /c ""C:\path with spaces\strategy.bat"" form verbatim.
  const child = spawn(
    process.env.ComSpec || 'cmd.exe',
    ['/d', '/s', '/c', `""${batPath}""`],
    {
      cwd: strategyDir,
      windowsHide: true,
      windowsVerbatimArguments: true,
      // Do not use detached mode here: on Windows it allocates a separate
      // console. service.bat's FOR /F helpers (findstr, powershell, etc.) then
      // create several visible CMD windows even though the parent was hidden.
      detached: false,
      stdio: 'ignore',
    }
  );
  const removeTemporaryBat = () => {
    if (!temporaryBatPath) return;
    try { fs.unlinkSync(temporaryBatPath); } catch { /* cleanup on next launch */ }
  };
  child.once('exit', removeTemporaryBat);
  await new Promise((resolve, reject) => {
    child.once('spawn', resolve);
    child.once('error', (error) => {
      removeTemporaryBat();
      reject(error);
    });
  });
  child.unref();
}

async function evaluateStrategyAgainstTargets(zapretDir, stratFile, targetsSubset, timeoutSec, previewCtx) {
  if (isWin) {
    const settings = loadSettings();
    const executableName = settings.packetEngine === 'winws' ? 'winws.exe' : 'winws2.exe';
    await killExistingWinwsProcessesOnWindows();
    if (settings.packetEngine === 'winws') {
      const parsed = parseBatWinwsArgs(zapretDir, stratFile, 'winws');
      const child = spawn(parsed.winwsPath, parsed.args, {
        cwd: parsed.cwd,
        windowsHide: true,
        detached: true,
        stdio: 'ignore',
      });
      child.unref();
    } else {
      await launchStrategyBat(zapretDir, stratFile, settings.packetEngine);
    }
    if (!(await waitForWindowsProcess(executableName))) {
      throw new Error(`${stratFile}: ${executableName} не запустился через стратегию.`);
    }
    try {
      const maxParallelTargets = Math.min(8, Math.max(2, os.cpus().length));
      return await mapWithConcurrency(
        targetsSubset,
        maxParallelTargets,
        (target) => checkSingleTargetWindows(target, timeoutSec)
      );
    } finally {
      await killExistingWinwsProcessesOnWindows();
    }
  }

  // Preview sandbox mode
  await new Promise((r) => setTimeout(r, timeoutSec <= 2 ? 95 : 170));
  const { baselineByStrat, liveGhPing, liveGhApiPing, excludeTxt } = previewCtx;
  const hist = baselineByStrat.get(stratFile.toLowerCase());
  const batFull = path.join(zapretDir, stratFile);
  const rawBat = fs.existsSync(batFull) ? fs.readFileSync(batFull, 'utf8') : '';
  const githubExcludedInList = /(?:^|\r?\n)github\.com(?:\r?\n|$)/i.test(excludeTxt);
  const usesListExclude = /--hostlist-exclude=[^\r\n]*list-exclude\.txt/i.test(rawBat);
  const hasDedicatedGithubRule = /--hostlist-domains=[^\r\n]*github\.com/i.test(rawBat);
  const hasFixed4pdaOrYa = /4pda_to\.bin|sni=ya\.ru/i.test(rawBat);
  const hasFixedGoogle = /--ip-id=zero.*seqovl=681/i.test(rawBat);
  const hasRawTsFoolingOnGithub =
    /--filter-tcp=[^\r\n]*list-general\.txt[^\r\n]*--dpi-desync=(?:fake|hostfakesplit)/i.test(rawBat) &&
    !hasDedicatedGithubRule &&
    !(githubExcludedInList && usesListExclude);

  return targetsSubset.map((t) => {
    const prev = hist ? hist.targets.find((pt) => pt.id.toLowerCase() === t.id.toLowerCase()) : null;
    const jitter = Math.floor((Math.random() - 0.5) * 4);

    if (t.category === 'github') {
      const ok = !hasRawTsFoolingOnGithub;
      const basePing = t.id.toLowerCase().includes('api') ? liveGhApiPing : liveGhPing;
      return {
        id: t.id,
        category: 'github',
        isPingOnly: false,
        http: ok ? 'OK' : 'ERROR',
        tls12: ok ? 'OK' : 'ERROR',
        tls13: 'UNSUP',
        pingMs: Math.max(15, (basePing || 45) + jitter),
      };
    }

    if (stratFile === 'general (ALT11).bat' || stratFile === 'general (ALT13).bat' || /^custom\s*-/i.test(stratFile)) {
      if (!t.isPingOnly && (hasFixed4pdaOrYa || hasFixedGoogle || /^custom\s*-/i.test(stratFile))) {
        const baseP = prev && prev.pingMs ? prev.pingMs : t.category === 'youtube' ? 68 : 32;
        const reorderPenalty = stratFile === 'general (ALT13).bat' && t.category === 'discord' ? 2 : 0;
        return {
          id: t.id,
          category: t.category,
          isPingOnly: false,
          http: 'OK',
          tls12: 'OK',
          tls13: 'UNSUP',
          pingMs: Math.max(12, baseP + reorderPenalty + jitter),
        };
      }
    }

    if (prev) {
      return {
        ...prev,
        pingMs: prev.pingMs ? Math.max(10, prev.pingMs + jitter) : null,
      };
    }

    return {
      id: t.id,
      category: t.category,
      isPingOnly: t.isPingOnly,
      http: t.isPingOnly ? 'NA' : 'OK',
      tls12: t.isPingOnly ? 'NA' : 'OK',
      tls13: t.isPingOnly ? 'NA' : 'UNSUP',
      pingMs: 36 + jitter,
    };
  });
}

export function stopTestSuite() {
  if (testJob.running) {
    testJob.aborted = true;
  }
  return getTestJobState();
}

export async function startTestSuite({ strategies: requestedStrategies, categories, mode = 'standard' } = {}) {
  if (testJob.running) {
    throw new Error('Тестирование уже выполняется');
  }

  const settings = loadSettings();
  const zapretDir = settings.zapretDir;
  const allStrats = readStrategies(zapretDir).map((s) => s.fileName);
  const selectedList =
    Array.isArray(requestedStrategies) && requestedStrategies.length > 0
      ? allStrats.filter((f) => requestedStrategies.includes(f))
      : allStrats;

  if (selectedList.length === 0) {
    throw new Error('Не выбрано ни одной стратегии для тестирования');
  }

  let targets = parseTargetsFile(zapretDir);
  if (Array.isArray(categories) && categories.length > 0 && !categories.includes('all')) {
    targets = targets.filter((t) => categories.includes(t.category));
  }
  if (targets.length === 0) {
    throw new Error('В utils/targets.txt нет целей для выбранных категорий');
  }

  const isExpress = mode === 'express' && selectedList.length > 3 && targets.length > 3;

  const wasRunningBefore = runtimeState.running ? runtimeState.activeStrategy : null;
  if (wasRunningBefore) {
    await stopStrategyProcess();
  }

  testJob = {
    running: true,
    aborted: false,
    mode: isExpress ? 'express' : 'standard',
    phaseLabel: isExpress ? 'Этап 1 из 2: быстрый отсев' : null,
    startedAt: Date.now(),
    finishedAt: null,
    currentStrategy: selectedList[0],
    completedCount: 0,
    totalCount: selectedList.length,
    progressPct: 0,
    results: [],
    savedFileName: null,
    error: null,
  };
  notifyRuntimeChanged();

  // Run asynchronously so HTTP request returns immediately and UI polls / receives progress
  (async () => {
    try {
      const { latestRun } = readTestHistory(zapretDir);
      const baselineByStrat = new Map();
      if (latestRun) {
        for (const s of latestRun.strategies) {
          baselineByStrat.set(s.fileName.toLowerCase(), s);
        }
      }
      const excludePath = path.join(zapretDir, 'lists', 'list-exclude.txt');
      const excludeTxt = fs.existsSync(excludePath) ? fs.readFileSync(excludePath, 'utf8') : '';
      const liveGhPing = !isWin ? (await measureTcpConnectMs('github.com', 443, 2000)) || 44 : null;
      const liveGhApiPing = !isWin ? (await measureTcpConnectMs('api.github.com', 443, 2000)) || 46 : null;
      const previewCtx = { baselineByStrat, liveGhPing, liveGhApiPing, excludeTxt };

      if (isExpress) {
        // Pick up to 3 fast marker targets across priority categories (youtube, discord, cloudflare/github)
        const markerByCat = new Map();
        for (const t of targets) {
          if (t.isPingOnly) continue;
          if (!markerByCat.has(t.category)) {
            markerByCat.set(t.category, t);
          }
        }
        const markerTargets = Array.from(markerByCat.values()).slice(0, 3);
        const stage1Pool = markerTargets.length > 0 ? markerTargets : targets.slice(0, 3);

        for (let i = 0; i < selectedList.length; i++) {
          if (testJob.aborted) break;
          const stratFile = selectedList[i];
          testJob.currentStrategy = stratFile;
          const stage1Results = await evaluateStrategyAgainstTargets(
            zapretDir,
            stratFile,
            stage1Pool,
            2,
            previewCtx
          );
          const metrics = computeStrategyMetrics(stratFile, 'express-screen', stage1Results);
          testJob.results.push(metrics);
          testJob.completedCount = i + 1;
          testJob.progressPct = Math.round(((i + 1) / selectedList.length) * 65);
          notifyRuntimeChanged();
        }

        if (!testJob.aborted) {
          // Select top 5 finalists that passed screening (>= 50% score)
          const finalists = [...testJob.results]
            .filter((r) => r.overallScore >= 50)
            .sort((a, b) => {
              if (b.overallScore !== a.overallScore) return b.overallScore - a.overallScore;
              return (a.avgPingMs ?? 9999) - (b.avgPingMs ?? 9999);
            })
            .slice(0, 5)
            .map((r) => r.fileName);

          if (finalists.length > 0) {
            testJob.phaseLabel = `Этап 2 из 2: точная проверка лидеров (${finalists.length})`;
            testJob.totalCount = finalists.length;
            testJob.completedCount = 0;
            notifyRuntimeChanged();

            for (let j = 0; j < finalists.length; j++) {
              if (testJob.aborted) break;
              const stratFile = finalists[j];
              testJob.currentStrategy = stratFile;
              const fullTargetResults = await evaluateStrategyAgainstTargets(
                zapretDir,
                stratFile,
                targets,
                4,
                previewCtx
              );
              const fullMetrics = computeStrategyMetrics(stratFile, 'express', fullTargetResults);
              const idx = testJob.results.findIndex((r) => r.fileName === stratFile);
              if (idx !== -1) {
                testJob.results[idx] = fullMetrics;
              }
              testJob.completedCount = j + 1;
              testJob.progressPct = 65 + Math.round(((j + 1) / finalists.length) * 35);
              notifyRuntimeChanged();
            }
          } else {
            testJob.progressPct = 100;
          }
        }
      } else {
        for (let i = 0; i < selectedList.length; i++) {
          if (testJob.aborted) break;
          const stratFile = selectedList[i];
          testJob.currentStrategy = stratFile;
          const targetResults = await evaluateStrategyAgainstTargets(
            zapretDir,
            stratFile,
            targets,
            4,
            previewCtx
          );
          const metrics = computeStrategyMetrics(stratFile, 'standard', targetResults);
          testJob.results.push(metrics);
          testJob.completedCount = i + 1;
          testJob.progressPct = Math.round(((i + 1) / selectedList.length) * 100);
          notifyRuntimeChanged();
        }
      }

      if (!testJob.aborted && testJob.results.length > 0 && isWin) {
        const resultsDir = path.join(zapretDir, 'utils', 'test results');
        fs.mkdirSync(resultsDir, { recursive: true });
        const fileName = `test_results_${formatReportTimestamp(new Date())}.txt`;
        fs.writeFileSync(
          path.join(resultsDir, fileName),
          serializeTestReport(testJob.results, isExpress ? 'express' : 'standard'),
          'utf8'
        );
        testJob.savedFileName = fileName;
        const historyLimit = Number(settings.testHistoryLimit) || 0;
        if (historyLimit > 0) {
          const reports = fs.readdirSync(resultsDir).filter((name) => /^test_results_.*\.txt$/i.test(name)).sort().reverse();
          for (const oldReport of reports.slice(historyLimit)) fs.rmSync(path.join(resultsDir, oldReport), { force: true });
        }
      }
    } catch (err) {
      testJob.error = err instanceof Error ? err.message : String(err);
    } finally {
      testJob.running = false;
      testJob.phaseLabel = null;
      testJob.finishedAt = Date.now();
      testJob.currentStrategy = null;
      if (wasRunningBefore) {
        try {
          await startStrategyProcess(wasRunningBefore);
        } catch {
          // ignore
        }
      }
      appendEventLog('test', testJob.error ? 'Тестирование завершилось с ошибкой' : testJob.aborted ? 'Тестирование остановлено' : 'Тестирование завершено', {
        mode: testJob.mode,
        strategies: testJob.results.length,
        error: testJob.error,
      });
      notifyRuntimeChanged();
    }
  })();

  return getTestJobState();
}
