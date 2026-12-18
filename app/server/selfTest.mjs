import fs from 'node:fs';
import path from 'node:path';
import { parseBatWinwsArgs, readStrategies, REPO_ROOT } from './zapretAdapter.mjs';

const zapretDir = path.join(REPO_ROOT, 'zapret');
const failures = [];
const assert = (condition, message) => { if (!condition) failures.push(message); };

for (const rel of ['app/static/index.html', 'app/host/app.ico', 'app/host/ZapretControl.cs', 'app/host/NativeServer.ps1', 'zapret/bin/WinDivert64.sys', 'zapret/lua/wssize-compensate.lua']) {
  assert(fs.existsSync(path.join(REPO_ROOT, rel)), `Отсутствует ${rel}`);
}

let testedStrategies = 0;
for (const engine of ['winws2', 'winws']) {
  const strategies = readStrategies(zapretDir, engine);
  assert(strategies.length > 0, `Стратегии ${engine} не найдены`);
  for (const strategy of strategies) {
    try {
      const parsed = parseBatWinwsArgs(zapretDir, strategy.fileName, engine);
      assert(parsed.executableName === `${engine}.exe`, `${strategy.fileName}: ожидался ${engine}.exe`);
      assert(parsed.args.length > 0, `${strategy.fileName}: нет аргументов`);
      assert(!parsed.args.some((arg) => /%[A-Za-z][A-Za-z0-9_]*%/.test(arg)), `${strategy.fileName}: остались нераскрытые переменные service.bat`);
      if (engine === 'winws2') {
        const wsIndex = parsed.args.indexOf('--name=GooglevideoWS');
        const firstRegularProfile = parsed.args.findIndex((arg) => /^--name=/.test(arg) && arg !== '--name=GooglevideoWS');
        assert(wsIndex === -1 || firstRegularProfile === -1 || wsIndex < firstRegularProfile, `${strategy.fileName}: нарушен порядок профиля YouTube WS`);
      }
      assert(fs.existsSync(parsed.winwsPath), `${strategy.fileName}: отсутствует ${parsed.executableName}`);
      for (const arg of parsed.args.filter((item) => item.startsWith('--lua-init=@'))) {
        const luaPath = arg.slice('--lua-init=@'.length);
        assert(fs.existsSync(luaPath), `${strategy.fileName}: отсутствует Lua-файл ${path.basename(luaPath)}`);
      }
      testedStrategies++;
    } catch (error) {
      failures.push(`${engine}/${strategy.fileName}: ${error instanceof Error ? error.message : String(error)}`);
    }
  }
}

const serviceScript = fs.readFileSync(path.join(zapretDir, 'service.bat'), 'utf8');
assert(/set\s+"LOCAL_VERSION=2\.0\.0"/i.test(serviceScript), 'service.bat не соответствует Zapret 2.0.0');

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
console.log(`Release self-test passed: ${testedStrategies} engine strategies`);
