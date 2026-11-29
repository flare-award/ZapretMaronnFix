import fs from 'node:fs';
import path from 'node:path';
import { parseBatWinwsArgs, readStrategies, REPO_ROOT } from './zapretAdapter.mjs';

const zapretDir = path.join(REPO_ROOT, 'zapret');
const failures = [];
const assert = (condition, message) => { if (!condition) failures.push(message); };

for (const rel of ['app/static/index.html', 'app/host/app.ico', 'app/host/ZapretControl.cs', 'app/host/NativeServer.ps1', 'zapret/bin/WinDivert64.sys']) {
  assert(fs.existsSync(path.join(REPO_ROOT, rel)), `Отсутствует ${rel}`);
}

const strategies = readStrategies(zapretDir);
assert(strategies.length > 0, 'Стратегии не найдены');
for (const strategy of strategies) {
  try {
    const parsed = parseBatWinwsArgs(zapretDir, strategy.fileName);
    assert(parsed.args.length > 0, `${strategy.fileName}: нет аргументов`);
    assert(fs.existsSync(parsed.winwsPath), `${strategy.fileName}: отсутствует ${parsed.executableName}`);
  } catch (error) {
    failures.push(`${strategy.fileName}: ${error instanceof Error ? error.message : String(error)}`);
  }
}
assert(strategies.some((item) => /winws2\.exe/i.test(item.commandPreview)), 'Не найдена рабочая стратегия winws2');

const ico = fs.readFileSync(path.join(REPO_ROOT, 'app', 'host', 'app.ico'));
assert(ico.readUInt16LE(0) === 0 && ico.readUInt16LE(2) === 1 && ico.readUInt16LE(4) >= 3, 'Некорректный app.ico');
for (const rel of ['app/host/ZapretControl.cs', 'app/host/NativeServer.ps1']) {
  const data = fs.readFileSync(path.join(REPO_ROOT, rel));
  assert(data[0] === 0xef && data[1] === 0xbb && data[2] === 0xbf, `${rel}: нет UTF-8 BOM`);
  const text = data.toString('utf8');
  assert(!/(^|[^\r])\n/.test(text), `${rel}: найдены строки без CRLF`);
}

if (failures.length) {
  console.error(failures.map((item) => `- ${item}`).join('\n'));
  process.exit(1);
}
console.log(`Release self-test passed: ${strategies.length} strategies`);
