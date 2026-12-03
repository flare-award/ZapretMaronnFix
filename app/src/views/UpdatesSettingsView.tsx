import React, { useEffect, useRef, useState } from 'react';
import {
  RefreshCw,
  FolderOpen,
  ExternalLink,
  Download,
  Upload,
  Archive,
  RotateCcw,
  Settings2,
  Bell,
  Rocket,
  Activity,
  Youtube,
  CheckCircle2,
  ArrowUpCircle,
  Save,
  LayoutPanelLeft,
  Search,
  Info,
  Cpu,
} from 'lucide-react';
import { api } from '../api';
import { ModalBackdrop } from '../components/ModalBackdrop';
import { SeamlessSelect } from '../components/SeamlessSelect';
import type {
  AppProgramUpdateResult,
  AppSettings,
  FullAppState,
  UpdateCheckResult,
} from '../types';

interface UpdatesSettingsViewProps {
  mode?: 'settings' | 'about';
  state: FullAppState;
  updateInfo: UpdateCheckResult | null;
  checkingUpdate: boolean;
  onCheckUpdate: () => void;
  appUpdateInfo: AppProgramUpdateResult | null;
  checkingAppUpdate: boolean;
  onCheckAppUpdate: () => void;
  onUpdateInfoLoaded: (info: UpdateCheckResult) => void;
  onUpdateSettings: (patch: Partial<AppSettings>) => void;
  onStateUpdated: (nextState: FullAppState) => void;
  onNotify: (msg: string, isError?: boolean) => void;
}

export const UpdatesSettingsView: React.FC<UpdatesSettingsViewProps> = ({
  mode = 'settings',
  state,
  updateInfo,
  checkingUpdate,
  onCheckUpdate,
  appUpdateInfo,
  checkingAppUpdate,
  onCheckAppUpdate,
  onUpdateInfoLoaded,
  onUpdateSettings,
  onStateUpdated,
  onNotify,
}) => {
  const { settings, zapretInfo, appUpdateState } = state;
  const [customDir, setCustomDir] = useState<string>(settings.zapretDir);
  const [backupBusy, setBackupBusy] = useState<boolean>(false);
  const [downloadingZapretZip, setDownloadingZapretZip] = useState<boolean>(false);
  const [installingAppUpdate, setInstallingAppUpdate] = useState<boolean>(false);
  const [installPhaseText, setInstallPhaseText] = useState<string>('');
  const [settingsQuery, setSettingsQuery] = useState<string>('');
  const zipInputRef = useRef<HTMLInputElement | null>(null);
  const configImportRef = useRef<HTMLInputElement | null>(null);

  useEffect(() => {
    setCustomDir(settings.zapretDir);
  }, [settings.zapretDir]);

  const handleOpenExternal = (url: string) => {
    api.openExternalUrl(url);
  };

  const handleDownloadLatestZapret = async () => {
    if (state.platform.os !== 'win32') {
      window.open('/api/updates/download-latest', '_blank', 'noopener,noreferrer');
    }
    setDownloadingZapretZip(true);
    try {
      const res = await api.downloadLatestZapretZip();
      if (res.updateInfo) {
        onUpdateInfoLoaded(res.updateInfo);
      }
      onNotify(`Запущено скачивание ${res.assetName || 'Zapret (.zip)'}`);
    } catch (err) {
      onNotify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setDownloadingZapretZip(false);
    }
  };

  const waitForRestartAndReload = (previousBootId?: string, previousSha?: string | null) => {
    const startedAt = Date.now();
    let sawServerDown = false;

    const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

    (async () => {
      await sleep(350);
      while (Date.now() - startedAt < 40000) {
        const ctrl = new AbortController();
        const timeoutId = setTimeout(() => ctrl.abort(), 1200);
        try {
          const res = await fetch(`/api/state?_t=${Date.now()}`, {
            cache: 'no-store',
            signal: ctrl.signal,
          });
          clearTimeout(timeoutId);
          if (res.ok) {
            const nextState = (await res.json()) as FullAppState;
            const bootChanged = Boolean(
              previousBootId && nextState.serverBootId && nextState.serverBootId !== previousBootId
            );
            const shaChanged = Boolean(
              previousSha &&
                nextState.appUpdateState?.installedSha &&
                nextState.appUpdateState.installedSha !== previousSha
            );
            if (bootChanged || shaChanged || sawServerDown) {
              window.location.replace(`${window.location.pathname}?updated=${Date.now()}`);
              return;
            }
          } else {
            sawServerDown = true;
          }
        } catch {
          clearTimeout(timeoutId);
          sawServerDown = true;
        }
        await sleep(350);
      }

      setInstallingAppUpdate(false);
      onNotify('Сервер перезапускается дольше обычного. Обновите окно или перезапустите программу.', true);
    })();
  };

  const handleInstallFromGitHub = async () => {
    const prevBootId = state.serverBootId;
    const prevSha = state.appUpdateState?.installedSha || null;
    setInstallingAppUpdate(true);
    setInstallPhaseText('Подготовка обновления...');
    try {
      const res = await api.installAppUpdate();
      if (res.restarting) {
        setInstallPhaseText('Перезапуск программы...');
        waitForRestartAndReload(prevBootId, prevSha);
      } else {
        setInstallPhaseText('Перезагрузка интерфейса...');
        setTimeout(() => {
          window.location.replace(`${window.location.pathname}?updated=${Date.now()}`);
        }, 450);
      }
    } catch (err) {
      setInstallingAppUpdate(false);
      onNotify(err instanceof Error ? err.message : String(err), true);
    }
  };

  const handleZipFileSelected = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;

    const prevBootId = state.serverBootId;
    const prevSha = state.appUpdateState?.installedSha || null;
    setInstallingAppUpdate(true);
    setInstallPhaseText(`Чтение архива ${file.name}...`);
    try {
      const base64 = await new Promise<string>((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(String(reader.result || ''));
        reader.onerror = () => reject(new Error('Не удалось прочитать выбранный ZIP-файл'));
        reader.readAsDataURL(file);
      });

      const res = await api.installAppUpdate(base64);
      if (res.restarting) {
        setInstallPhaseText('Перезапуск программы...');
        waitForRestartAndReload(prevBootId, prevSha);
      } else {
        setInstallPhaseText('Перезагрузка интерфейса...');
        setTimeout(() => {
          window.location.replace(`${window.location.pathname}?updated=${Date.now()}`);
        }, 450);
      }
    } catch (err) {
      setInstallingAppUpdate(false);
      onNotify(err instanceof Error ? err.message : String(err), true);
    }
  };

  const handleRollbackUpdate = async () => {
    const prevBootId = state.serverBootId;
    setInstallingAppUpdate(true);
    setInstallPhaseText('Восстановление предыдущей версии...');
    try {
      await api.rollbackAppUpdate();
      waitForRestartAndReload(prevBootId, state.appUpdateState?.installedSha || null);
    } catch (err) {
      setInstallingAppUpdate(false);
      onNotify(err instanceof Error ? err.message : String(err), true);
    }
  };

  const handleExportConfig = async () => {
    setBackupBusy(true);
    try {
      const bundle = await api.exportConfig();
      const jsonStr = JSON.stringify(bundle, null, 2);
      const blob = new Blob([jsonStr], { type: 'application/json;charset=utf-8' });
      const url = URL.createObjectURL(blob);
      const dateTag = new Date().toISOString().slice(0, 10);
      const a = document.createElement('a');
      a.href = url;
      a.download = `zapret-control-config-${dateTag}.json`;
      document.body.appendChild(a);
      a.click();
      document.body.removeChild(a);
      URL.revokeObjectURL(url);
      onNotify('Конфигурация экспортирована в файл .json');
    } catch (err) {
      onNotify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBackupBusy(false);
    }
  };

  const handleImportConfigFile = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;

    setBackupBusy(true);
    try {
      const text = await file.text();
      const parsed = JSON.parse(text) as Record<string, unknown>;
      const res = await api.importConfig(parsed);
      onStateUpdated(res.state);
      onNotify(`Конфигурация восстановлена (профилей: ${res.profilesCount})`);
    } catch (err) {
      onNotify(
        err instanceof SyntaxError
          ? 'Выбранный файл не является корректным JSON'
          : err instanceof Error
            ? err.message
            : String(err),
        true
      );
    } finally {
      setBackupBusy(false);
    }
  };

  const handleSaveBackup = async () => {
    setBackupBusy(true);
    try {
      const res = await api.saveBackups();
      onStateUpdated(res.state);
      onNotify(`Резервная копия списков сохранена (${res.saved.length})`);
    } catch (err) {
      onNotify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBackupBusy(false);
    }
  };

  const handleRestoreBackup = async () => {
    setBackupBusy(true);
    try {
      const res = await api.restoreBackups();
      onStateUpdated(res.state);
      onNotify(
        res.restored.length > 0
          ? `Восстановлено списков: ${res.restored.length}`
          : 'Резервные копии пока отсутствуют'
      );
    } catch (err) {
      onNotify(err instanceof Error ? err.message : String(err), true);
    } finally {
      setBackupBusy(false);
    }
  };

  const handleOpenFolder = async () => {
    try {
      const res = await api.openZapretFolder();
      if (res.note) onNotify(res.note);
    } catch (err) {
      onNotify(err instanceof Error ? err.message : String(err), true);
    }
  };

  type SwitchSetting = { key: keyof AppSettings; title: string; desc: string };
  const startupSwitches: SwitchSetting[] = [
    { key: 'launchOnWindowsStartup', title: 'Автоматически открывать Zapret при запуске компьютера', desc: 'Запускает программу после входа в Windows' },
    { key: 'startMinimizedToTray', title: 'Запускать Zapret в свёрнутом виде', desc: 'При автозапуске не открывает главное окно' },
    { key: 'autoStartStrategyOnLaunch', title: 'Включать обход при запуске программы', desc: 'Сразу запускает стратегию текущего профиля' },
  ];
  const behaviorSwitches: SwitchSetting[] = [
    { key: 'minimizeToTrayOnClose', title: 'Сворачивать в трей при закрытии окна', desc: 'Крестик скрывает окно, а обход продолжает работать' },
    { key: 'autoRestartOnCrash', title: 'Перезапускать при неожиданном сбое', desc: 'Восстанавливает обход после сбоя, сна ПК или сброса сети' },
    { key: 'autoRestartOnFilterChange', title: 'Сразу применять изменения фильтров и списков', desc: 'Перезапускает активный обход после изменений' },
  ];
  const updateSwitches: SwitchSetting[] = [
    { key: 'autoUpdateApp', title: 'Автообновление программы', desc: 'Автоматически устанавливает новую версию Zapret Control' },
    { key: 'autoCheckUpdates', title: 'Проверять обновления Zapret при запуске', desc: 'Ищет новые версии компонентов и стратегий Zapret' },
  ];
  const historySwitches: SwitchSetting[] = [
    { key: 'trackStrategyHistory', title: 'История работоспособности стратегий', desc: 'Показывает последний реальный результат и дату проверки' },
    { key: 'eventLogEnabled', title: 'Журнал событий', desc: 'Записывает только важные действия программы' },
    { key: 'efficientBackgroundMode', title: 'Экономный фоновый режим', desc: 'Снижает частоту второстепенных обновлений в трее' },
  ];
  const notificationSwitches: SwitchSetting[] = [
    { key: 'nativeNotificationsEnabled', title: 'Нативные уведомления Windows', desc: 'Разрешает программе показывать системные уведомления' },
    { key: 'notifyTestCompleted', title: 'Завершение тестирования', desc: 'Сообщает, когда проверка стратегий закончена' },
    { key: 'notifyAppUpdates', title: 'Обновления Zapret Control', desc: 'Сообщает о новой версии программы' },
    { key: 'notifyZapretUpdates', title: 'Обновления Zapret', desc: 'Сообщает о новых компонентах и стратегиях' },
  ];

  const isClassicStackedLayout = settings.connectLayout === 'stacked';
  const showBestCards = settings.showBestStrategyCards !== false;
  const developerMode = Boolean(settings.developerMode);
  const query = settingsQuery.trim().toLocaleLowerCase('ru-RU');
  const itemMatches = (...terms: string[]) => !query || terms.join(' ').toLocaleLowerCase('ru-RU').includes(query);
  const visibleSwitches = (items: SwitchSetting[]) => items.filter((item) => itemMatches(item.title, item.desc));
  const searchableSettingsText = [
    ...startupSwitches, ...behaviorSwitches, ...updateSwitches, ...historySwitches, ...notificationSwitches,
  ].map((item) => `${item.title} ${item.desc}`).join(' ') + ' тема цветовая схема интерфейса масштаб размер текста панелей кнопок значков акцент короткие названия стратегий сортировка списка стратегий карточки лучших стратегий список стратегий под кнопкой подключения режим разработчика движок обработки трафика winws winws2 youtube ws загрузка видео googlevideo папка zapret резервные копии отчёты тестирования записи журнала копии системного hosts';
  const noSearchResults = Boolean(query) && !searchableSettingsText.toLocaleLowerCase('ru-RU').includes(query);

  const localBuildLabel =
    appUpdateInfo?.currentShortSha || appUpdateState?.installedShortSha
      ? `#${appUpdateInfo?.currentShortSha || appUpdateState?.installedShortSha}`
      : 'Локальная';
  const localChangelog = (state.changelog || [])[0] || null;
  const latestAppChanges = appUpdateInfo?.updateAvailable && appUpdateInfo.releaseNotes?.length
    ? {
        version: appUpdateInfo.releaseVersion || 'новой сборки',
        date: appUpdateInfo.releaseDate || null,
        changes: appUpdateInfo.releaseNotes,
      }
    : localChangelog;

  const renderSwitchRow = (item: SwitchSetting, checkedOverride?: boolean, onToggleOverride?: () => void) => {
    const checked = checkedOverride ?? Boolean(settings[item.key]);
    const dependentNotification = ['notifyTestCompleted', 'notifyAppUpdates', 'notifyZapretUpdates'].includes(String(item.key));
    return (
      <div key={String(item.key)} className={`m3-switch-row ${dependentNotification && !settings.nativeNotificationsEnabled ? 'setting-disabled' : ''}`}>
        <div className="m3-switch-info"><div className="m3-switch-title">{item.title}</div><div className="m3-switch-desc">{item.desc}</div></div>
        <button type="button" role="switch" aria-checked={checked} disabled={dependentNotification && !settings.nativeNotificationsEnabled} className={`m3-switch ${checked ? 'checked' : ''}`} onClick={onToggleOverride || (() => onUpdateSettings({ [item.key]: !checked }))}><span className="m3-switch-thumb" /></button>
      </div>
    );
  };

  const renderSwitchSection = (title: string, icon: React.ReactNode, items: SwitchSetting[]) => {
    const visible = visibleSwitches(items);
    if (visible.length === 0) return null;
    return <div className="m3-card settings-section-card"><div className="settings-section-title"><div className="brand-mark">{icon}</div><span>{title}</span></div><div className="settings-rows">{visible.map((item) => renderSwitchRow(item))}</div></div>;
  };

  return (
    <div className="content-container">
      {mode === 'about' && (
        <>
          <div className="m3-card about-hero">
            <div className="about-hero-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 12, minWidth: 0 }}>
                <div className="brand-mark">
                  {appUpdateInfo?.updateAvailable ? <ArrowUpCircle size={19} /> : <Info size={18} />}
                </div>
                <div style={{ minWidth: 0 }}>
                  <div style={{ fontSize: 16, fontWeight: 650 }}>Zapret Control {state.appVersion}</div>
                  <div className="about-status-line">
                    {appUpdateInfo
                      ? appUpdateInfo.updateAvailable
                        ? `Доступно обновление · #${appUpdateInfo.latestShortSha}`
                        : `Установлена актуальная сборка · ${localBuildLabel}`
                      : 'Управление Zapret без установки службы'}
                  </div>
                </div>
              </div>

              <div className="about-actions">
                {appUpdateInfo?.updateAvailable && (
                  <button type="button" className="btn btn-primary" disabled={installingAppUpdate || checkingAppUpdate} onClick={handleInstallFromGitHub}>
                    <Download size={14} />
                    Обновить
                  </button>
                )}
                <button
                  type="button"
                  className={appUpdateInfo?.updateAvailable ? 'btn btn-surface' : 'btn btn-tonal'}
                  disabled={installingAppUpdate}
                  onClick={onCheckAppUpdate}
                >
                  <RefreshCw size={14} className={checkingAppUpdate ? 'spin-icon' : ''} />
                  {checkingAppUpdate ? 'Проверка...' : 'Проверить'}
                </button>
              </div>
            </div>

            {latestAppChanges && (
              <div className="latest-changes">
                <div className="latest-changes-title">
                  Что нового в версии {latestAppChanges.version}
                  {latestAppChanges.date
                    ? ` · ${new Date(`${latestAppChanges.date}T00:00:00`).toLocaleDateString('ru-RU')}`
                    : ''}
                </div>
                <ul>
                  {latestAppChanges.changes.map((change, index) => <li key={index}>{change}</li>)}
                </ul>
              </div>
            )}

            <div className="about-secondary-actions">
              {state.rollbackInfo?.available && (
                <button type="button" className="btn btn-surface" disabled={installingAppUpdate} onClick={handleRollbackUpdate}>
                  <RotateCcw size={14} />
                  Откатить обновление
                </button>
              )}
              <input ref={zipInputRef} type="file" accept=".zip,application/zip" style={{ display: 'none' }} onChange={handleZipFileSelected} />
              <button type="button" className="btn btn-surface" disabled={installingAppUpdate} onClick={() => zipInputRef.current?.click()}>
                <Archive size={14} />
                Обновить из ZIP
              </button>
              <button type="button" className="btn btn-surface" onClick={() => handleOpenExternal('https://github.com/flare-award/ZapretMaronnFix/releases')}>
                <ExternalLink size={14} />
                Релизы
              </button>
            </div>
          </div>

          <div className="m3-card about-update-card">
            <div className="about-update-head">
              <div style={{ display: 'flex', alignItems: 'center', gap: 11 }}>
                <div className="brand-mark">
                  {updateInfo?.updateAvailable ? <ArrowUpCircle size={19} /> : <CheckCircle2 size={19} />}
                </div>
                <div>
                  <div style={{ fontSize: 15.5, fontWeight: 600 }}>Компоненты Zapret</div>
                  <div className="about-status-line">
                    Установлено v{zapretInfo.localVersion}
                    {updateInfo ? ` · последний релиз v${updateInfo.latestVersion}` : ` · стратегий: ${zapretInfo.strategyCount}`}
                  </div>
                </div>
              </div>

              <div className="about-actions">
                {updateInfo?.updateAvailable && (
                  <button type="button" className="btn btn-surface" onClick={() => onUpdateSettings({ skippedZapretVersion: updateInfo.latestVersion })}>
                    <CheckCircle2 size={14} />
                    Пропустить обновление
                  </button>
                )}
                <button type="button" className="btn btn-tonal" onClick={onCheckUpdate}>
                  <RefreshCw size={14} className={checkingUpdate ? 'spin-icon' : ''} />
                  {checkingUpdate ? 'Проверка...' : 'Проверить'}
                </button>
              </div>
            </div>

            <div className="about-secondary-actions">
              <button type="button" className="btn btn-surface" onClick={() => handleOpenExternal('https://github.com/Flowseal/zapret-discord-youtube/releases')}>
                <ExternalLink size={14} />
                Релизы Zapret
              </button>
              <button type="button" className="btn btn-tonal" disabled={downloadingZapretZip} onClick={handleDownloadLatestZapret}>
                <Download size={14} />
                {downloadingZapretZip ? 'Загрузка...' : 'Скачать Zapret'}
              </button>
            </div>

            {updateInfo?.releaseNotes && (
              <div className="release-notes-compact">
                <strong>{updateInfo.releaseName}</strong>
                <div>{updateInfo.releaseNotes}</div>
              </div>
            )}
          </div>
        </>
      )}

      {mode === 'settings' && (
        <>
          <div className="settings-search-panel">
            <div className="input-wrap settings-search-wrap">
              <Search size={16} className="input-icon" />
              <input
                className="m3-input with-icon settings-search-input"
                value={settingsQuery}
                onChange={(event) => setSettingsQuery(event.target.value)}
                placeholder="Найти настройку"
                aria-label="Поиск по настройкам"
              />
            </div>
          </div>
          {noSearchResults && <div className="settings-search-empty">Настройки по этому запросу не найдены</div>}

          {itemMatches('интерфейс тема цветовая схема масштаб размер текста панелей кнопок значков акцент цвет карточки лучшие рекомендации короткие названия стратегии сортировка список под кнопкой подключение вертикальная раскладка разработчик конструктор параметры движка расположение') && (
            <div className="m3-card settings-section-card">
              <div className="settings-section-title"><div className="brand-mark"><LayoutPanelLeft size={18} /></div><span>Интерфейс</span></div>
              <div className="settings-rows">
                {itemMatches('тема тёмная светлая системная') && (
                  <div className="m3-switch-row"><div className="m3-switch-info"><div className="m3-switch-title">Тема</div><div className="m3-switch-desc">Цветовая схема интерфейса</div></div><div className="chip-row">{([['dark', 'Тёмная'], ['light', 'Светлая'], ['system', 'Системная']] as const).map(([theme, label]) => <button key={theme} type="button" className={`m3-chip ${settings.theme === theme ? 'selected' : ''}`} onClick={() => onUpdateSettings({ theme })}>{label}</button>)}</div></div>
                )}
                {itemMatches('масштаб интерфейса компактный по умолчанию просторный') && (
                  <div className="m3-switch-row"><div className="m3-switch-info"><div className="m3-switch-title">Масштаб интерфейса</div><div className="m3-switch-desc">Размер текста, панелей, кнопок и значков</div></div><div className="chip-row">{([['compact', 'Компактный'], ['standard', 'По умолчанию'], ['comfortable', 'Просторный']] as const).map(([density, label]) => <button key={density} type="button" className={`m3-chip ${settings.density === density ? 'selected' : ''}`} onClick={() => onUpdateSettings({ density })}>{label}</button>)}</div></div>
                )}
                {itemMatches('акцент цвет синий голубой бирюзовый зелёный жёлтый оранжевый красный розовый фиолетовый') && (
                  <div className="m3-switch-row"><div className="m3-switch-info"><div className="m3-switch-title">Акцент</div><div className="m3-switch-desc">Цвет основных кнопок и выделений</div></div><div className="accent-options" role="radiogroup" aria-label="Цвет акцента">{([['blue', 'Синий', '#79a9f5'], ['cyan', 'Бирюзовый', '#35b8b2'], ['green', 'Зелёный', '#55b984'], ['yellow', 'Жёлтый', '#d2ad25'], ['orange', 'Оранжевый', '#e78a35'], ['red', 'Красный', '#df5b55'], ['pink', 'Розовый', '#df78ad'], ['violet', 'Фиолетовый', '#a98ae8']] as const).map(([accent, label, color]) => <button key={accent} type="button" role="radio" aria-checked={settings.accent === accent} aria-label={label} title={label} className={`accent-swatch ${settings.accent === accent ? 'selected' : ''}`} style={{ '--swatch': color } as React.CSSProperties} onClick={() => onUpdateSettings({ accent })} />)}</div></div>
                )}
                {itemMatches('короткие названия стратегий') && renderSwitchRow({ key: 'shortStrategyNames', title: 'Короткие названия стратегий', desc: 'Показывает ALT11 вместо general (ALT11)' })}
                {itemMatches('сортировка списка стратегий лучший результат задержка название') && (
                  <div className="settings-choice-row"><div className="m3-switch-title">Сортировка списка стратегий</div><div className="settings-radio-options" role="radiogroup">{([['best', 'Лучший результат'], ['latency', 'По задержке (мс)'], ['name', 'По названию (А-Я)']] as const).map(([value, label]) => <button key={value} type="button" role="radio" aria-checked={settings.strategySortMode === value} className="settings-radio-option" onClick={() => onUpdateSettings({ strategySortMode: value })}><span className={`settings-radio-dot ${settings.strategySortMode === value ? 'selected' : ''}`} />{label}</button>)}</div></div>
                )}
                {itemMatches('карточки лучших стратегий тесты рекомендации') && renderSwitchRow({ key: 'showBestStrategyCards', title: 'Карточки лучших стратегий во вкладке «Тесты»', desc: 'Быстрые рекомендации для сервисов' })}
                {itemMatches('список стратегий под кнопкой подключения расположение') && renderSwitchRow({ key: 'connectLayout', title: 'Список стратегий под кнопкой подключения', desc: 'Вертикальная раскладка главного экрана' }, isClassicStackedLayout, () => onUpdateSettings({ connectLayout: isClassicStackedLayout ? 'split' : 'stacked' }))}
                {itemMatches('режим разработчика конструктор стратегий') && renderSwitchRow({ key: 'developerMode', title: 'Режим разработчика', desc: 'Конструктор своих стратегий и параметры движка' }, developerMode)}
              </div>
            </div>
          )}

          {itemMatches('движок обработка трафика winws winws2 классический рекомендуемый') && (
            <div className="m3-card settings-section-card">
              <div className="settings-section-title"><div className="brand-mark"><Cpu size={18} /></div><span>Движок обработки трафика</span></div>
              <div className="engine-selector" role="radiogroup" aria-label="Движок обработки трафика">
                <button type="button" role="radio" aria-checked={settings.packetEngine === 'winws2'} className={`engine-option ${settings.packetEngine === 'winws2' ? 'selected' : ''}`} onClick={() => onUpdateSettings({ packetEngine: 'winws2', engineUpgradePromptSeen: true })}><span><strong>winws2</strong><small>Новый и рекомендуемый</small></span><p>Актуальные стратегии и новые возможности.</p></button>
                <button type="button" role="radio" aria-checked={settings.packetEngine === 'winws'} className={`engine-option ${settings.packetEngine === 'winws' ? 'selected' : ''}`} onClick={() => onUpdateSettings({ packetEngine: 'winws', engineUpgradePromptSeen: true })}><span><strong>winws</strong><small>Классический</small></span><p>Совместимость со старыми стратегиями.</p></button>
              </div>
            </div>
          )}

          {itemMatches('youtube ws загрузка видео googlevideo скорость режим') && (
            <div className="m3-card settings-section-card">
              <div className="settings-section-title"><div className="brand-mark"><Youtube size={18} /></div><div><span>YouTube WS</span><div className="m3-switch-desc">Помогает загрузке видео через отдельный профиль Googlevideo, иногда ценой скорости</div></div></div>
              <div className="settings-radio-options youtube-ws-options" role="radiogroup">{([['disabled', 'Выключен'], ['ws-disorder', 'Стандартный'], ['ws-disorder2', 'Альтернативный'], ['ws-fake', 'Усиленный']] as const).map(([value, label]) => <button key={value} type="button" role="radio" aria-checked={settings.youtubeWsMode === value} className="settings-radio-option" onClick={() => onUpdateSettings({ youtubeWsMode: value })}><span className={`settings-radio-dot ${settings.youtubeWsMode === value ? 'selected' : ''}`} />{label}</button>)}</div>
            </div>
          )}

          {renderSwitchSection('Автозапуск', <Rocket size={18} />, startupSwitches)}
          {renderSwitchSection('Поведение программы', <Settings2 size={18} />, behaviorSwitches)}
          {renderSwitchSection('Обновления', <RefreshCw size={18} />, updateSwitches)}
          {renderSwitchSection('Уведомления', <Bell size={18} />, notificationSwitches)}
          {renderSwitchSection('Фоновая работа и история', <Activity size={18} />, historySwitches)}

          {itemMatches('папка zapret резервные копии экспорт импорт восстановить отчёты тестирования записи журнала копии hosts хранение') && (
            <div className="m3-card settings-section-card">
              <div className="settings-section-title"><div className="brand-mark"><Archive size={18} /></div><span>Папка Zapret и резервные копии</span></div>
              {itemMatches('папка zapret сменить открыть') && <div className="settings-folder-row"><input type="text" className="m3-input mono" value={customDir} onChange={(event) => setCustomDir(event.target.value)} /><button type="button" className="btn btn-tonal" disabled={customDir.trim() === settings.zapretDir} onClick={() => onUpdateSettings({ zapretDir: customDir.trim() })}><Save size={14} />Сменить папку</button><button type="button" className="btn btn-surface" onClick={handleOpenFolder}><FolderOpen size={14} />Открыть</button></div>}
              <div className="retention-grid">
                {itemMatches('отчёты тестирования хранение') && <div className="retention-control"><span>Отчёты тестирования</span><SeamlessSelect fullWidth value={String(settings.testHistoryLimit)} options={[{ value: '10', label: 'Последние 10' }, { value: '20', label: 'Последние 20' }, { value: '50', label: 'Последние 50' }, { value: '0', label: 'Неограниченно' }]} onChange={(value) => onUpdateSettings({ testHistoryLimit: Number(value) })} /></div>}
                {itemMatches('записи журнала хранение') && <div className="retention-control"><span>Записи журнала</span><SeamlessSelect fullWidth value={String(settings.eventLogLimit)} options={[{ value: '100', label: 'Последние 100' }, { value: '200', label: 'Последние 200' }, { value: '500', label: 'Последние 500' }, { value: '0', label: 'Неограниченно' }]} onChange={(value) => onUpdateSettings({ eventLogLimit: Number(value) })} /></div>}
                {itemMatches('копии системного hosts хранение') && <div className="retention-control"><span>Копии системного Hosts</span><SeamlessSelect fullWidth value={String(settings.hostsBackupLimit)} options={[{ value: '3', label: 'Последние 3' }, { value: '5', label: 'Последние 5' }, { value: '10', label: 'Последние 10' }, { value: '0', label: 'Неограниченно' }]} onChange={(value) => onUpdateSettings({ hostsBackupLimit: Number(value) })} /></div>}
              </div>
              {itemMatches('резервные копии экспорт импорт восстановить') && <div className="settings-backup-actions"><button type="button" className="btn btn-primary" disabled={backupBusy} onClick={handleExportConfig}><Download size={14} />Экспорт конфигурации</button><input ref={configImportRef} type="file" accept=".json,application/json" hidden onChange={handleImportConfigFile} /><button type="button" className="btn btn-tonal" disabled={backupBusy} onClick={() => configImportRef.current?.click()}><Upload size={14} />Импорт конфигурации</button><button type="button" className="btn btn-surface" disabled={backupBusy} onClick={handleSaveBackup}><Archive size={14} />Бэкап списков</button><button type="button" className="btn btn-surface" disabled={backupBusy} onClick={handleRestoreBackup}><RotateCcw size={14} />Восстановить списки</button></div>}
            </div>
          )}
        </>
      )}

      {/* Modal Overlay while Installing Self-Update */}
      {mode === 'about' && installingAppUpdate && (
        <ModalBackdrop>
          <div
            className="modal-panel"
            style={{
              maxWidth: '430px',
              alignItems: 'center',
              textAlign: 'center',
              padding: '28px 24px',
            }}
          >
            <div className="brand-mark" style={{ width: '46px', height: '46px', borderRadius: '14px' }}>
              <RefreshCw size={22} className="spin-icon" />
            </div>
            <div style={{ fontSize: '16px', fontWeight: 600 }}>Обновление Zapret Control</div>
            <div style={{ fontSize: '13px', color: 'var(--m3-text-secondary)', lineHeight: 1.5 }}>
              {installPhaseText}
            </div>
          </div>
        </ModalBackdrop>
      )}
    </div>
  );
};
